using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace YCBox.Core.DeepClean
{
    /// <summary>
    /// 一条软件数据规则：某个软件在用户文件夹里的几个子文件夹，里面的文件可以删（缓存、日志、更新下载等）。
    /// 路径相对于用户文件夹，某一级可以写 *（如 User Data\*\Cache 覆盖浏览器的每个配置）。
    /// </summary>
    public sealed class AppDataRule
    {
        internal AppDataRule(string id, string app, string what, string description, bool checkedByDefault, string[] processes, params string[] paths)
        {
            Id = id;
            App = app;
            What = what;
            Description = description;
            CheckedByDefault = checkedByDefault;
            Processes = processes ?? new string[0];
            Paths = paths;
        }

        public string Id { get; }

        /// <summary>软件名，如“QQ 浏览器”。</summary>
        public string App { get; }

        /// <summary>是什么，如“网页缓存”。</summary>
        public string What { get; }

        public string Description { get; }

        /// <summary>默认勾选 = 删了不丢数据、软件会自己重建；否则要用户看过再勾。</summary>
        public bool CheckedByDefault { get; }

        /// <summary>软件的进程名（不带 .exe）；账户已登录且软件在运行时不清。</summary>
        public IReadOnlyList<string> Processes { get; }

        public IReadOnlyList<string> Paths { get; }

        /// <summary>只删名字符合的文件（如 thumbcache_*.db）；null 为全部。</summary>
        public string FilePattern { get; internal set; }

        /// <summary>修改时间比这还新的文件不动；日志留下最近一天的，方便软件出问题时排查。</summary>
        public TimeSpan MinAge { get; internal set; }

        /// <summary>额外条件（如“已经升级到微信 4”）；不满足时这条规则不生成项目。</summary>
        internal Func<string, IDictionary<string, string>, bool> Condition { get; set; }
    }

    /// <summary>微信、QQ、企业微信、腾讯会议、WPS、钉钉、酷狗等软件的分项规则（来自测试机的细分调研）。</summary>
    public static class AppDataRules
    {
        private static readonly string[] Chromium = { "Cache", "Code Cache", "GPUCache", @"Service Worker\CacheStorage", @"Service Worker\ScriptCache" };
        private static readonly TimeSpan Day = TimeSpan.FromDays(1);

        private static string[] Under(string prefix, params string[] subs) => subs.Select(s => prefix + @"\" + s).ToArray();

        public static readonly IReadOnlyList<AppDataRule> Rules = new[]
        {
            // ---- 网页缓存：默认勾选 ----
            new AppDataRule("qqbrowser-cache", "QQ 浏览器", "网页缓存", "网页的缓存，打开网页时会重新下载。不影响书签、密码和登录。",
                true, new[] { "QQBrowser" }, Under(@"AppData\Local\Tencent\QQBrowser\User Data\*", Chromium)),
            new AppDataRule("360chromex-cache", "360 极速浏览器X", "网页缓存", "网页的缓存，打开网页时会重新下载。不影响书签、密码和登录。",
                true, new[] { "360ChromeX" }, Under(@"AppData\Local\360ChromeX\Chrome\User Data\*", Chromium)),
            new AppDataRule("dingtalk-cache", "钉钉", "网页缓存", "钉钉内置网页的缓存，用到时会重新下载。不影响聊天记录。",
                true, new[] { "DingTalk" }, Under(@"AppData\Local\DingTalk_*", Chromium)),
            new AppDataRule("kugou-cache", "酷狗音乐", "网页和图片缓存", "页面和歌手图片的缓存，用到时会重新下载。不影响下载的歌曲。",
                true, new[] { "KuGou" }, @"AppData\Roaming\KuGou8\CefCache*\Cache", @"AppData\Roaming\KuGou8\CefCache*\Code Cache", @"AppData\Roaming\KuGou8\ImagesCache"),
            new AppDataRule("wechat3-xweb", "微信（旧版）", "网页缓存", "微信 3.x 内置网页的缓存，用到时会重新下载。不影响聊天记录。",
                true, new[] { "WeChat", "Weixin" }, @"AppData\Roaming\Tencent\WeChat\xweb\web_ng\Cache", @"AppData\Roaming\Tencent\WeChat\xweb\web_ng\Code Cache"),
            new AppDataRule("wemeet-webcache", "腾讯会议", "网页缓存", "腾讯会议内置网页的缓存，用到时会重新下载。",
                true, new[] { "wemeetapp" }, @"AppData\Roaming\Tencent\WeMeet\Global\Data\WebkitCacheData"),
            new AppDataRule("inetcache", "Windows", "网页缓存", "IE 和系统组件的网页缓存。", true, null,
                @"AppData\Local\Microsoft\Windows\INetCache") { MinAge = Day },
            new AppDataRule("thumbcache", "Windows", "缩略图缓存", "图片和视频的缩略图，打开文件夹时会重新生成。", true, null,
                @"AppData\Local\Microsoft\Windows\Explorer") { FilePattern = "thumbcache_*.db" },

            // ---- 日志和崩溃转储：默认勾选，留下最近一天 ----
            new AppDataRule("qq-logs", "QQ", "日志", "QQ 的运行日志，不影响聊天记录。", true, new[] { "QQ" },
                @"AppData\Roaming\Tencent\QQ\Logs") { MinAge = Day },
            new AppDataRule("wemeet-logs", "腾讯会议", "日志", "腾讯会议的运行日志。", true, new[] { "wemeetapp" },
                @"AppData\Roaming\Tencent\WeMeet\Global\Logs") { MinAge = Day },
            new AppDataRule("wxdrive-logs", "企业微信", "微盘日志", "企业微信微盘的运行日志，不影响微盘里的文件。", true, new[] { "WXWork", "WXDrive" },
                @"AppData\Roaming\WXDrive\logs") { MinAge = Day },
            new AppDataRule("dingtalk-logs", "钉钉", "日志", "钉钉和钉钉直播的运行日志，不影响聊天记录。", true, new[] { "DingTalk" },
                @"AppData\Roaming\DingTalk\log", @"AppData\Roaming\dinglive\logs") { MinAge = Day },
            new AppDataRule("kugou-logs", "酷狗音乐", "日志", "酷狗音乐的运行日志。", true, new[] { "KuGou" },
                @"AppData\Roaming\KuGou8\log") { MinAge = Day },
            new AppDataRule("bytertc-logs", "音视频组件", "日志", "部分会议、直播软件使用的音视频组件留下的日志。", true, null,
                @"AppData\Roaming\BytertcLog") { MinAge = Day },
            new AppDataRule("360safe-dump", "360 安全卫士", "崩溃转储", "程序出错时留下的转储文件，只用于排查问题。", true, new[] { "360Safe", "360Tray" },
                @"AppData\Roaming\360Safe\firstaid") { FilePattern = "*.dmp", Condition = (p, i) => Is360Installed() },

            // ---- 软件更新下载、升级残留：默认勾选 ----
            new AppDataRule("gstar-update", "浩辰 CAD 看图", "更新下载", "已经下载过的更新包。", true, new[] { "DWGFastView", "GstarCAD" },
                @"AppData\Roaming\Gstarsoft\*\Download", @"AppData\Roaming\Gstarsoft\*\Update"),
            new AppDataRule("wechat3-leftover", "微信（旧版）", "升级后留下的旧程序", "已经升级到微信 4，旧版 3.x 的插件半年以上没用过。不影响聊天记录。",
                true, new[] { "WeChat", "Weixin" }, @"AppData\Roaming\Tencent\WeChat\XPlugin") { Condition = UpgradedToWeChat4 },

            // ---- 已卸载、已停用软件的残留：要用户确认 ----
            new AppDataRule("360safe-leftover", "360 安全卫士", "卸载后留下的文件", "这台电脑上已经没有 360 安全卫士，这是它留下的数据和转储文件。",
                false, new[] { "360Safe", "360Tray" }, @"AppData\Roaming\360Safe") { Condition = (p, i) => !Is360Installed() },
            new AppDataRule("qqguild", "QQ 频道", "已停用的旧程序", "QQ 频道独立版已经停用，频道功能在 QQ 里。删了以后这个账户的 QQ 频道快捷方式打不开。",
                false, new[] { "QQGuild" }, @"AppData\Local\Tencent\QQGuild"),

            // ---- 要用户确认：默认不勾 ----
            new AppDataRule("wemeet-res", "腾讯会议", "资源包", "虚拟背景、美颜等资源，用到时要重新下载。", false, new[] { "wemeetapp" },
                @"AppData\Roaming\Tencent\WeMeet\Global\Data\DynamicResourcePackage"),
            new AppDataRule("wechat-radium", "微信", "小程序缓存", "小程序的本地数据，部分小程序要重新登录。", false, new[] { "Weixin", "WeChat", "WeChatAppEx" },
                @"AppData\Roaming\Tencent\xwechat\radium\users"),
            new AppDataRule("qq-skins", "QQ", "表情和皮肤", "下载过的表情和皮肤，用到时要重新下载。", false, new[] { "QQ" },
                @"AppData\Roaming\Tencent\QQ\Skins"),
            new AppDataRule("qqbrowser-idb", "QQ 浏览器", "网站离线数据", "网站存在本机的数据，网页里没保存的草稿、离线内容会丢失。", false, new[] { "QQBrowser" },
                @"AppData\Local\Tencent\QQBrowser\User Data\*\IndexedDB"),
            new AppDataRule("qq-group-images", "QQ", "群聊图片", "群聊里收到的图片，删了以后聊天记录里看不到原图。", false, new[] { "QQ" },
                @"Documents\Tencent Files\*\Image\Group", @"Documents\Tencent Files\*\Image\Group2"),
            new AppDataRule("wps-backup", "WPS", "自动备份", "WPS 自动保存的文档备份，文档出问题时可以从这里找回。", false, new[] { "wps", "et", "wpp", "wpscloudsvr" },
                @"AppData\Roaming\kingsoft\office6\backup"),
            new AppDataRule("dingtalk-eapp", "钉钉", "小程序文件和语音", "钉钉小程序下载的文件和语音消息，删了以后要重新下载。", false, new[] { "DingTalk" },
                @"AppData\Roaming\DingTalk\*_v2\EAppFiles"),
        };

        /// <summary>升级到微信 4 后，3.x 的插件文件夹半年以上没变过，而且没有装着 3.x。</summary>
        private static bool UpgradedToWeChat4(string profile, IDictionary<string, string> installed)
        {
            if (!Directory.Exists(Path.Combine(profile, @"AppData\Roaming\Tencent\xwechat")))
                return false;
            if (installed != null && installed.TryGetValue("微信", out var v) && v.StartsWith("3.", StringComparison.Ordinal))
                return false;
            var old = Path.Combine(profile, @"AppData\Roaming\Tencent\WeChat\XPlugin");
            var cutoff = DateTime.Now.AddDays(-180);
            return !DeepCleaner.Walk(old, DateTime.MaxValue, null, CancellationToken.None).Any(f => f.LastWriteTime > cutoff);
        }

        /// <summary>360 安全卫士装在所有账户共用的位置，看主程序还在不在。</summary>
        private static bool Is360Installed()
        {
            foreach (var root in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            {
                var dir = Environment.GetFolderPath(root);
                if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, @"360\360Safe\360Safe.exe")))
                    return true;
            }
            return false;
        }

        /// <summary>“已安装软件”里要查版本的名字。</summary>
        internal static readonly string[] InstalledNames = { "微信" };

        /// <summary>每个账户、每条规则生成一项（文件夹都不存在的不生成）。</summary>
        public static List<DeepCleanTarget> Targets(IEnumerable<UserProfile> profiles, IDictionary<string, string> installed, ICollection<string> running)
        {
            var list = new List<DeepCleanTarget>();
            foreach (var p in profiles)
            {
                var loaded = IsLoggedOn(p.Sid);
                foreach (var rule in Rules)
                {
                    var folders = rule.Paths.SelectMany(path => Expand(p.Path, path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (folders.Count == 0)
                        continue;
                    if (rule.Condition != null && !rule.Condition(p.Path, installed))
                        continue;
                    var busy = loaded ? RunningApp(rule, running) : null;
                    var t = new DeepCleanTarget("app:" + rule.Id + ":" + p.Sid, rule.App + " · " + rule.What,
                        busy == null ? rule.Description : rule.Description + rule.App + " 正在运行，先退出再清理。",
                        Path.Combine(p.Path, rule.Paths[0]), DeepCleanKind.AppData, rule.MinAge, p)
                    {
                        Rule = rule,
                        RunningApp = busy,
                        CheckedByDefault = rule.CheckedByDefault && busy == null,
                    };
                    t.Folders.AddRange(folders);
                    list.Add(t);
                }
            }
            return list;
        }

        /// <summary>清理一项：账户已登录且软件在运行时整项跳过；只删规则里写明的文件夹。</summary>
        internal static void Clean(DeepCleanTarget t, DateTime now, DeepCleanResult result, CancellationToken token)
        {
            if (t.Owner != null && IsLoggedOn(t.Owner.Sid))
            {
                var busy = RunningApp(t.Rule, OldVersions.RunningPaths());
                if (busy != null)
                {
                    result.Errors.Add(t.Title + "：请先退出" + busy);
                    return;
                }
            }
            foreach (var folder in t.Folders)
            {
                token.ThrowIfCancellationRequested();
                if (IsRuleFolder(folder, t.Rule, t.Owner?.Path))
                    DeepCleaner.DeleteFiles(folder, now - t.MinAge, t.Rule.FilePattern, result, token);
            }
        }

        private static string RunningApp(AppDataRule rule, IEnumerable<string> running)
        {
            if (rule == null || rule.Processes.Count == 0)
                return null;
            foreach (var path in running)
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (rule.Processes.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                    return " " + rule.App;
            }
            return null;
        }

        /// <summary>账户是否已登录（它的注册表已加载）。没登录的账户，它的软件数据不会正在使用。</summary>
        internal static bool IsLoggedOn(string sid)
        {
            try
            {
                using (var key = Registry.Users.OpenSubKey(sid))
                    return key != null;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>把带 * 的相对路径展开成存在的文件夹；不进入联接。</summary>
        internal static IEnumerable<string> Expand(string profile, string relative)
        {
            var current = new List<string> { profile };
            foreach (var seg in relative.Split('\\'))
            {
                var next = new List<string>();
                foreach (var dir in current)
                {
                    if (seg.Contains("*"))
                    {
                        try
                        {
                            next.AddRange(Directory.GetDirectories(dir, seg).Where(d => !OldVersions.IsReparse(d)));
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                        {
                        }
                    }
                    else
                    {
                        var d = Path.Combine(dir, seg);
                        if (Directory.Exists(d) && !OldVersions.IsReparse(d))
                            next.Add(d);
                    }
                }
                current = next;
                if (current.Count == 0)
                    break;
            }
            return current;
        }

        /// <summary>文件夹必须正好对上规则里的某个路径（* 只匹配一级），防止路径算错时删到别处。</summary>
        internal static bool IsRuleFolder(string folder, AppDataRule rule, string profile)
        {
            if (rule == null || string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(profile) || folder.Contains(".."))
                return false;
            foreach (var path in rule.Paths)
            {
                var pattern = "^" + Regex.Escape(profile.TrimEnd('\\')) + @"\\"
                              + string.Join(@"\\", path.Split('\\').Select(s => Regex.Escape(s).Replace(@"\*", @"[^\\]*"))) + "$";
                if (Regex.IsMatch(folder.TrimEnd('\\'), pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    return !Directory.Exists(folder) || !OldVersions.IsReparse(folder);
            }
            return false;
        }
    }
}
