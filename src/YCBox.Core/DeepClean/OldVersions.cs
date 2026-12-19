using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace YCBox.Core.DeepClean
{
    /// <summary>
    /// 一处会攒下旧版本的文件夹：里面是一个个以版本号命名的子文件夹（如 wmpf_Applet\2.0.10436.6）。
    /// 路径相对于用户文件夹；末尾是 \* 时，下面每个子文件夹各算一处（微信每个插件一个文件夹）。
    /// </summary>
    public sealed class OldVersionRule
    {
        public OldVersionRule(string id, string product, string what, string relativePath, string installedName = null)
        {
            Id = id;
            Product = product;
            What = what;
            RelativePath = relativePath;
            InstalledName = installedName;
        }

        public string Id { get; }

        /// <summary>软件名，如“企业微信”。</summary>
        public string Product { get; }

        /// <summary>是什么，如“小程序运行库”。</summary>
        public string What { get; }

        public string RelativePath { get; }

        /// <summary>
        /// 升级安装包：给出“已安装软件”里的名字时，不高于已安装版本的安装包全部删掉（已经装过了），
        /// 而不是只留最新的一个。查不到已安装版本时退回“只留最新”。
        /// </summary>
        public string InstalledName { get; }

        /// <summary>默认是否勾选。升级包可能正等着装，默认不勾，让用户自己确认。</summary>
        public bool CheckedByDefault => InstalledName == null;
    }

    /// <summary>旧版本规则：同一处只留版本号最大的一个，正在运行的版本不动。</summary>
    public static class OldVersions
    {
        public static readonly IReadOnlyList<OldVersionRule> Rules = new[]
        {
            new OldVersionRule("wxwork-upgrade", "企业微信", "升级安装包", @"AppData\Roaming\Tencent\WXWork\upgrade", installedName: "企业微信"),
            new OldVersionRule("wxwork-wmpf", "企业微信", "小程序运行库", @"AppData\Roaming\Tencent\WXWork\wmpf_Applet"),
            new OldVersionRule("wxwork-ocr", "企业微信", "文字识别组件", @"AppData\Roaming\Tencent\WXWork\WeChatOCR"),
            new OldVersionRule("wxwork-cef", "企业微信", "浏览器内核", @"AppData\Roaming\Tencent\WXWork\cef"),
            new OldVersionRule("wxwork-flutter", "企业微信", "界面组件", @"AppData\Roaming\Tencent\WXWork\FlutterPlugins"),
            new OldVersionRule("wxwork-docconvert", "企业微信", "文档转换组件", @"AppData\Roaming\Tencent\WXWork\WxWorkDocConvert"),
            new OldVersionRule("wxwork-drive", "企业微信", "微盘组件", @"AppData\Roaming\Tencent\WXWork\WXDrive_x64"),
            new OldVersionRule("wxwork-mail", "企业微信", "邮件组件", @"AppData\Roaming\Tencent\WXWork\WeMailNode_x64"),
            new OldVersionRule("wechat4-plugins", "微信", "插件", @"AppData\Roaming\Tencent\xwechat\XPlugin\Plugins\*"),
            new OldVersionRule("wechat3-plugins", "微信（旧版）", "插件", @"AppData\Roaming\Tencent\WeChat\XPlugin\Plugins\*"),
            new OldVersionRule("qq-cef", "QQ", "浏览器内核", @"AppData\Roaming\Tencent\QQ\libcef"),
            new OldVersionRule("qqguild", "QQ 频道", "程序", @"AppData\Local\Tencent\QQGuild"),
            new OldVersionRule("wps", "WPS", "程序", @"AppData\Local\Kingsoft\WPS Office"),
            new OldVersionRule("dingtalk-webview", "钉钉", "网页组件", @"AppData\Roaming\DingTalk\plugins\x64\dtwebview"),
            new OldVersionRule("360se", "360 安全浏览器", "程序", @"AppData\Roaming\secoresdk\360se6\Application"),
            new OldVersionRule("360chromex", "360 极速浏览器X", "程序", @"AppData\Local\360ChromeX\Chrome\Application"),
        };

        // 1.2、1.2.3、2.0.10436.6、9.7.12-197、91.20230808.1
        private static readonly Regex VersionName = new Regex(@"^\d+(\.\d+){1,3}(-\d+)?$", RegexOptions.CultureInvariant);

        internal static bool IsVersionName(string name) => VersionName.IsMatch(name ?? "");

        /// <summary>把版本号拆成数字比较：“9.7.12-197”→ 9,7,12,197。</summary>
        internal static long[] Parse(string name)
        {
            var parts = name.Split('.', '-');
            var result = new long[parts.Length];
            for (var i = 0; i < parts.Length; i++)
                long.TryParse(parts[i], out result[i]);
            return result;
        }

        internal static int Compare(string a, string b)
        {
            var x = Parse(a);
            var y = Parse(b);
            for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                var c = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
                if (c != 0)
                    return c;
            }
            return 0;
        }

        /// <summary>
        /// 一处里该删的版本文件夹：只留版本号最大的一个；给了已安装版本时，不高于它的都删。
        /// 正在运行的程序所在的版本一律保留。
        /// </summary>
        internal static List<string> Pick(IEnumerable<string> versionDirs, string installed, ICollection<string> running, out string kept)
        {
            var dirs = versionDirs.Where(d => IsVersionName(Path.GetFileName(d)))
                                  .OrderByDescending(d => Path.GetFileName(d), Comparer<string>.Create(Compare))
                                  .ToList();
            kept = null;
            var remove = new List<string>();
            if (dirs.Count == 0)
                return remove;
            for (var i = 0; i < dirs.Count; i++)
            {
                var name = Path.GetFileName(dirs[i]);
                var old = installed != null ? Compare(name, installed) <= 0 : i > 0;
                if (old && !IsRunning(dirs[i], running))
                    remove.Add(dirs[i]);
                else if (kept == null)
                    kept = name;
            }
            return remove;
        }

        private static bool IsRunning(string dir, ICollection<string> running)
        {
            var prefix = dir.TrimEnd('\\') + "\\";
            return running.Any(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>每个账户、每条规则生成一项（没有旧版本的不生成）。</summary>
        public static List<DeepCleanTarget> Targets(IEnumerable<UserProfile> profiles, IDictionary<string, string> installedVersions, ICollection<string> running)
        {
            var list = new List<DeepCleanTarget>();
            foreach (var p in profiles)
            {
                foreach (var rule in Rules)
                {
                    string installed = null;
                    if (rule.InstalledName != null && installedVersions != null)
                        installedVersions.TryGetValue(rule.InstalledName, out installed);
                    var remove = new List<string>();
                    var kept = new List<string>();
                    foreach (var parent in Parents(p.Path, rule.RelativePath))
                    {
                        string[] subs;
                        try
                        {
                            subs = Directory.GetDirectories(parent);
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                        {
                            continue;
                        }
                        remove.AddRange(Pick(subs.Where(s => !IsReparse(s)), installed, running, out var k));
                        if (k != null)
                            kept.Add(k);
                    }
                    if (remove.Count == 0)
                        continue;
                    var t = new DeepCleanTarget("old:" + rule.Id + ":" + p.Sid, rule.Product + " · " + rule.What + "旧版本",
                        Describe(rule, remove.Count, kept), Path.Combine(p.Path, rule.RelativePath.TrimEnd('*', '\\')),
                        DeepCleanKind.OldVersions, TimeSpan.Zero, p) { CheckedByDefault = rule.CheckedByDefault };
                    t.Folders.AddRange(remove);
                    list.Add(t);
                }
            }
            return list;
        }

        private static string Describe(OldVersionRule rule, int count, List<string> kept)
        {
            if (rule.InstalledName != null)
                return "已经装过的 " + count + " 个升级包。";
            if (kept.Count == 1)
                return "保留正在用的 " + kept[0] + "，删除 " + count + " 个旧版本。";
            return "每个组件保留最新版本，删除 " + count + " 个旧版本。";
        }

        private static IEnumerable<string> Parents(string profile, string relative)
        {
            if (!relative.EndsWith(@"\*", StringComparison.Ordinal))
            {
                var dir = Path.Combine(profile, relative);
                if (Directory.Exists(dir) && !IsReparse(dir))
                    yield return dir;
                yield break;
            }
            var root = Path.Combine(profile, relative.Substring(0, relative.Length - 2));
            string[] subs;
            try
            {
                subs = Directory.Exists(root) && !IsReparse(root) ? Directory.GetDirectories(root) : new string[0];
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                yield break;
            }
            foreach (var s in subs)
                if (!IsReparse(s))
                    yield return s;
        }

        internal static bool IsReparse(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>
        /// 要删的文件夹必须是某条规则所在位置下、以版本号命名的直接子文件夹，防止路径算错删到别处。
        /// </summary>
        internal static bool IsDeletable(string folder, string profile)
        {
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(profile) || !IsVersionName(Path.GetFileName(folder)))
                return false;
            var parent = Path.GetDirectoryName(folder);
            foreach (var rule in Rules)
            {
                if (rule.RelativePath.EndsWith(@"\*", StringComparison.Ordinal))
                {
                    var root = Path.Combine(profile, rule.RelativePath.Substring(0, rule.RelativePath.Length - 2));
                    if (string.Equals(Path.GetDirectoryName(parent), root, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                else if (string.Equals(parent, Path.Combine(profile, rule.RelativePath), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>已安装软件的版本（规则里用到的名字 → 版本号）。</summary>
        public static Dictionary<string, string> InstalledVersions()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var wanted = Rules.Where(r => r.InstalledName != null).Select(r => r.InstalledName).Concat(AppDataRules.InstalledNames).Distinct().ToList();
            if (wanted.Count == 0)
                return result;
            try
            {
                foreach (var app in Uninstall.AppScanner.Scan())
                {
                    foreach (var name in wanted)
                    {
                        if (!string.Equals(app.Name, name, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(app.Version) || !IsVersionName(app.Version))
                            continue;
                        if (!result.TryGetValue(name, out var have) || Compare(app.Version, have) > 0)
                            result[name] = app.Version;
                    }
                }
            }
            catch (Exception)
            {
            }
            return result;
        }

        /// <summary>正在运行的程序的完整路径（所有账户的进程，需要管理员权限才看得全）。</summary>
        public static List<string> RunningPaths()
        {
            var list = new List<string>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    var h = OpenProcess(ProcessQueryLimitedInformation, false, p.Id);
                    if (h == IntPtr.Zero)
                        continue;
                    try
                    {
                        var sb = new StringBuilder(1024);
                        var size = sb.Capacity;
                        if (QueryFullProcessImageName(h, 0, sb, ref size))
                            list.Add(sb.ToString(0, size));
                    }
                    finally
                    {
                        CloseHandle(h);
                    }
                }
                catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
                {
                }
                finally
                {
                    p.Dispose();
                }
            }
            return list;
        }

        private const int ProcessQueryLimitedInformation = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(int access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
