using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace YCBox.Core.Moving
{
    /// <summary>搬家方式和风险等级。</summary>
    public enum MoveKind
    {
        /// <summary>个人文件夹（桌面、文档……）：用系统的“更改位置”，最稳妥。</summary>
        Personal,
        /// <summary>软件缓存：链接失效最多是缓存重新生成。</summary>
        Cache,
        /// <summary>软件数据：能搬，优先建议用软件自带的设置。</summary>
        Data,
    }

    public sealed class MoveCheck
    {
        /// <summary>不能搬的原因；能搬时为 null。</summary>
        public string Reason { get; internal set; }
        public bool Allowed => Reason == null;
        public MoveKind Kind { get; internal set; }
        /// <summary>是个人文件夹时不为 null。</summary>
        public KnownFolder Known { get; internal set; }
        /// <summary>这个软件自带改存储位置的设置时，告诉用户去哪里改。</summary>
        public string AppAdvice { get; internal set; }

        public string KindLabel => MoveRules.KindLabel(Kind);
        public string Explain => MoveRules.Explain(Kind);
    }

    /// <summary>
    /// 哪些文件夹能搬、属于哪一类、要搬去哪里。
    /// 只开放当前用户自己的文件夹：个人文件夹（改位置）和 AppData 里单个软件的数据或缓存（目录联接）。
    /// </summary>
    public static class MoveRules
    {
        public const string DefaultFolderName = "YCBoxMoving";

        private const string TooBroad = "这一层装着很多软件的数据，整个搬走风险太大。请进去选具体某个软件的文件夹。";
        private const string ProgramReason = "这是已安装的软件本身。请卸载后重新安装到其他盘，或者用软件自带的安装位置设置。";

        private static readonly List<KeyValuePair<Regex, string>> Blocked = new List<KeyValuePair<Regex, string>>();
        private static readonly List<KeyValuePair<Regex, string>> Advice = new List<KeyValuePair<Regex, string>>();
        private static readonly Regex CacheName = new Regex(
            @"(^|\\)([^\\]*cache[^\\]*|temp|tmp|logs?|crashpad|crash ?reports?|\.gradle|\.m2|\.nuget|\.npm|\.cache|\.cargo|\.rustup|go-build|pip|yarn|pnpm-store|\.android)(\\|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static MoveRules()
        {
            // 都是正则，相对于用户文件夹；\\ 是路径分隔符
            Block(@"AppData", TooBroad);
            Block(@"AppData\\(Local|LocalLow|Roaming)", TooBroad);
            Block(@"AppData\\Local\\Packages(\\.*)?", "这是微软商店应用的数据，不能做成链接。商店应用可以在“设置 → 应用”里直接移到其他盘。");
            Block(@"AppData\\Local\\Microsoft\\WindowsApps(\\.*)?", "这是微软商店应用的入口，不能搬。");
            Block(@"AppData\\(Local|LocalLow|Roaming)\\Microsoft(\\.*)?", "这是 Windows 和微软软件的数据，搬走可能让系统功能出问题。");
            Block(@"AppData\\Local\\Temp(\\.*)?", "这是临时文件，用“垃圾清理”直接清掉更好。");
            Block(@"AppData\\Local\\Programs(\\.*)?", ProgramReason);
            Block(@"AppData\\Local\\YCBox(\\.*)?", "这是 YCBox 自己的数据。");
            Block(@"(OneDrive[^\\]*|Dropbox|Google Drive|iCloudDrive|Box)(\\.*)?",
                "这是网盘的同步文件夹，网盘软件不支持链接。请在网盘软件的设置里修改同步位置。");
            Block(@"(.*\\)?(360[^\\]*|Huorong|QQPCMgr|Kaspersky Lab|Avast Software|AVG|Norton[^\\]*|McAfee[^\\]*|ESET|kingsoft\\kxescore)(\\.*)?",
                "这是安全软件的文件。安全软件会阻止搬家，或者搬完后自己失效。");

            Tip(@"Documents\\WeChat Files(\\.*)?|AppData\\Roaming\\Tencent\\WeChat(\\.*)?|Documents\\xwechat_files(\\.*)?",
                "更稳的做法：在微信“设置 → 文件管理”里直接修改文件保存位置。");
            Tip(@"Documents\\Tencent Files(\\.*)?|AppData\\Roaming\\Tencent\\(QQ|QQNT)(\\.*)?",
                "更稳的做法：在 QQ“设置 → 存储管理”里直接修改文件保存位置。");
            Tip(@"Documents\\WXWork(\\.*)?", "更稳的做法：在企业微信“设置 → 通用 → 文件存储位置”里修改。");
            Tip(@"AppData\\Local\\JianyingPro(\\.*)?", "更稳的做法：在剪映“全局设置”里修改草稿位置和缓存位置。");
            Tip(@"AppData\\Roaming\\DingTalk(\\.*)?", "更稳的做法：在钉钉“设置 → 通用 → 文件保存位置”里修改。");
            Tip(@"\.gradle(\\.*)?", "也可以设置环境变量 GRADLE_USER_HOME 指向其他盘。");
            Tip(@"\.nuget\\packages(\\.*)?", "也可以设置环境变量 NUGET_PACKAGES 指向其他盘。");
        }

        private static Regex Pattern(string regex) =>
            new Regex("^(" + regex + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static void Block(string relative, string reason) => Blocked.Add(new KeyValuePair<Regex, string>(Pattern(relative), reason));
        private static void Tip(string relative, string text) => Advice.Add(new KeyValuePair<Regex, string>(Pattern(relative), text));

        /// <summary>当前用户的用户文件夹（测试时可以改）。</summary>
        public static string Profile { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        public static string KindLabel(MoveKind kind)
        {
            switch (kind)
            {
                case MoveKind.Personal: return "个人文件夹 · 推荐";
                case MoveKind.Cache: return "软件缓存";
                default: return "软件数据";
            }
        }

        public static string Explain(MoveKind kind)
        {
            switch (kind)
            {
                case MoveKind.Personal:
                    return "这是 Windows 的个人文件夹。会用系统自带的“更改位置”功能搬过去，和在文件夹属性的“位置”页里修改一样，最稳妥。";
                case MoveKind.Cache:
                    return "这是软件的缓存。搬过去后原位置留一个链接，软件照常使用；最坏情况是软件更新后缓存重新生成，不影响使用。";
                default:
                    return "这是软件的数据（设置、记录等）。搬过去后原位置留一个链接，软件照常使用。少数软件更新时会重建文件夹，YCBox 每次启动都会检查，发现了会提示你一键修复。";
            }
        }

        /// <summary>判断一个文件夹能不能搬、属于哪一类。</summary>
        public static MoveCheck Check(string path)
        {
            var check = new MoveCheck();
            string full;
            try
            {
                full = Path.GetFullPath(path).TrimEnd('\\');
            }
            catch (Exception)
            {
                check.Reason = "路径无效。";
                return check;
            }

            if (Junction.IsJunction(full) || IsReparse(full))
            {
                check.Reason = "这已经是一个链接（可能已经搬过了）。搬过的文件夹可以在“搬家”页管理。";
                return check;
            }
            if (!Directory.Exists(full))
            {
                check.Reason = "只能搬文件夹。";
                return check;
            }
            if (Path.GetFileName(full).IndexOf(" (YCBox ", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                check.Reason = "这是 YCBox 搬家时留下的备份。可以在“搬家”页删除。";
                return check;
            }

            var known = KnownFolders.Match(full);
            if (known != null)
            {
                check.Known = known;
                check.Kind = MoveKind.Personal;
                return check;
            }

            var profile = Profile?.TrimEnd('\\');
            if (string.IsNullOrEmpty(profile) || !full.StartsWith(profile + "\\", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(full, profile, StringComparison.OrdinalIgnoreCase))
                    check.Reason = "这是你的整个用户文件夹，不能整个搬走。请进去选具体的文件夹。";
                else if (Regex.IsMatch(full, @"^[A-Za-z]:\\Program Files( \(x86\))?(\\|$)", RegexOptions.IgnoreCase))
                    check.Reason = ProgramReason;
                else
                    check.Reason = "目前只能搬你自己用户文件夹里的内容（个人文件夹、软件的数据和缓存）。";
                return check;
            }

            var relative = full.Substring(profile.Length + 1);
            foreach (var rule in Blocked)
            {
                if (rule.Key.IsMatch(relative))
                {
                    check.Reason = rule.Value;
                    return check;
                }
            }
            // 里面装着个人文件夹的上层文件夹也不能搬
            foreach (var folder in KnownFolders.All)
            {
                var current = folder.CurrentPath?.TrimEnd('\\');
                if (current != null && current.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    check.Reason = "这里面有个人文件夹“" + folder.Name + "”。请单独搬个人文件夹，或者进去选具体的文件夹。";
                    return check;
                }
            }

            check.Kind = CacheName.IsMatch(relative) ? MoveKind.Cache : MoveKind.Data;
            check.AppAdvice = Advice.FirstOrDefault(a => a.Key.IsMatch(relative)).Value;
            return check;
        }

        private static bool IsReparse(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>搬过去的位置：目标文件夹\盘符\原来的路径，例如 D:\YCBoxMoving\C\Users\me\AppData\Local\JianyingPro。</summary>
        public static string TargetFor(string source, string root)
        {
            var full = Path.GetFullPath(source).TrimEnd('\\');
            var drive = Path.GetPathRoot(full);
            var rest = full.Substring(drive.Length);
            var letter = drive.TrimEnd('\\', ':');
            return Path.Combine(root.TrimEnd('\\') + "\\", letter, rest);
        }

        /// <summary>默认的目标：除系统盘外、可用空间最大的本机 NTFS 硬盘上的 YCBoxMoving；没有就返回 null。</summary>
        public static string DefaultRoot()
        {
            var system = Path.GetPathRoot(Environment.SystemDirectory);
            DriveInfo best = null;
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Fixed || drive.DriveFormat != "NTFS")
                        continue;
                    if (string.Equals(drive.Name, system, StringComparison.OrdinalIgnoreCase) || IsRemovableBus(drive.Name))
                        continue;
                    if (best == null || drive.AvailableFreeSpace > best.AvailableFreeSpace)
                        best = drive;
                }
                catch (Exception)
                {
                    // 读不到的盘跳过
                }
            }
            return best == null ? null : Path.Combine(best.Name, DefaultFolderName);
        }

        /// <summary>检查目标文件夹能不能用；可以用返回 null。<paramref name="source"/> 不为空时还检查是不是同一个盘。</summary>
        public static string ValidateRoot(string root, string source = null)
        {
            if (string.IsNullOrWhiteSpace(root))
                return "还没有设置搬家的目标文件夹。";
            string full;
            try
            {
                full = Path.GetFullPath(root.Trim()).TrimEnd('\\');
                if (!Path.IsPathRooted(root.Trim()) || full.StartsWith(@"\\", StringComparison.Ordinal))
                    return "请填写本机磁盘上的完整路径，例如 D:\\" + DefaultFolderName + "。";
            }
            catch (Exception)
            {
                return "路径无效。";
            }

            var name = Path.GetPathRoot(full);
            DriveInfo drive;
            try
            {
                drive = new DriveInfo(name);
                if (!drive.IsReady)
                    return "找不到 " + name.TrimEnd('\\') + " 盘，或者它还没准备好。";
            }
            catch (Exception)
            {
                return "找不到 " + name.TrimEnd('\\') + " 盘。";
            }
            if (drive.DriveType != DriveType.Fixed || IsRemovableBus(name))
                return "只能搬到本机的固定硬盘。U 盘、移动硬盘、网络盘拔掉或断开后，软件会打不开。";
            if (drive.DriveFormat != "NTFS")
                return name.TrimEnd('\\') + " 盘是 " + drive.DriveFormat + " 格式，不支持链接和权限（FAT32 还放不下 4 GB 以上的文件）。请选 NTFS 格式的磁盘。";
            if (string.Equals(name, Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)), StringComparison.OrdinalIgnoreCase)
                && source == null)
                return "目标在系统盘上，搬过去不会腾出 C 盘空间。请选其他磁盘。";
            if (source != null)
            {
                var from = Path.GetFullPath(source).TrimEnd('\\');
                if (string.Equals(Path.GetPathRoot(from), name, StringComparison.OrdinalIgnoreCase))
                    return "目标和要搬的文件夹在同一个盘上，搬过去不会腾出空间。请在设置里换一个磁盘。";
            }
            return null;
        }

        /// <summary>U 盘、移动硬盘、存储卡（有些移动硬盘会被系统当成固定硬盘）。</summary>
        public static bool IsRemovableBus(string driveRoot)
        {
            try
            {
                var letter = driveRoot.TrimEnd('\\').TrimEnd(':');
                using (var handle = CreateFileW(@"\\.\" + letter + ":", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (handle.IsInvalid)
                        return false;
                    var query = new byte[12]; // StorageDeviceProperty, PropertyStandardQuery
                    var output = new byte[1024];
                    if (!DeviceIoControl(handle, 0x002D1400 /* IOCTL_STORAGE_QUERY_PROPERTY */, query, query.Length, output, output.Length, out var got, IntPtr.Zero)
                        || got < 32)
                        return false;
                    var bus = BitConverter.ToInt32(output, 28);
                    return bus == 7 /* USB */ || bus == 12 /* SD */ || bus == 13 /* MMC */;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize,
            out int returned, IntPtr overlapped);
    }
}
