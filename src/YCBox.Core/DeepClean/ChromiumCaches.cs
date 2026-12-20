using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace YCBox.Core.DeepClean
{
    /// <summary>
    /// 没写规则的软件里内嵌浏览器（Electron、CEF）的缓存：飞书、网易云音乐、各家客户端……
    /// 认法：并排有 Cache、Code Cache、GPUCache 这种布局（或 Cache 里有 Cache_Data），
    /// 只有 Chromium 会这样摆，所以不会误把软件自己叫 “Cache” 的数据当缓存。
    /// 思路参考 Roomy（MIT，krezio/roomy）的 CacheFinder。
    /// </summary>
    public static class ChromiumCaches
    {
        internal static readonly string[] CacheNames = { "Cache", "Code Cache", "GPUCache" };

        /// <summary>往下找几层（Local\软件\User Data\Default\Cache 是第 4 层）。</summary>
        internal const int MaxDepth = 6;

        /// <summary>
        /// 不在这里找的文件夹：浏览器本身（缓存交给垃圾清理，清了要重新登录网页的风险由用户自己在那边选）、
        /// 系统和开发工具（层级深、文件多，找起来慢，也不是内嵌浏览器）。
        /// </summary>
        internal static readonly HashSet<string> SkipTop = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft", "Google", "BraveSoftware", "Vivaldi", "Chromium", "Opera Software", "Mozilla", "Yandex", "CentBrowser",
            "Packages", "Temp", "CrashDumps", "D3DSCache", "IsolatedStorage", "VirtualStore", "ConnectedDevicesPlatform",
            "npm", "npm-cache", "pip", "Yarn", "NuGet", "pnpm", "pnpm-cache", "node-gyp", "JetBrains", "Python", "Java",
            "Docker", "Programs", "YCBox",
        };

        /// <summary>找的时候不进去的文件夹（文件很多，也不会有内嵌浏览器）。</summary>
        private static readonly HashSet<string> SkipInside = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "node_modules", ".git", "Extensions", "IndexedDB", "Local Storage", "Session Storage", "databases", "blob_storage",
        };

        private static readonly string[] AppDataParts = { @"AppData\Roaming", @"AppData\Local" };

        /// <summary>每个账户一项：没写规则的软件的内嵌浏览器缓存。</summary>
        public static List<DeepCleanTarget> Targets(IEnumerable<UserProfile> profiles, ICollection<string> running, CancellationToken token = default(CancellationToken))
        {
            var list = new List<DeepCleanTarget>();
            foreach (var p in profiles)
            {
                token.ThrowIfCancellationRequested();
                var covered = AppDataRules.Rules.SelectMany(r => r.Paths).SelectMany(path => AppDataRules.Expand(p.Path, path)).ToList();
                var found = Find(p.Path, token).Where(f => !covered.Any(c => SafeDelete.IsInside(f, c) || SafeDelete.IsInside(c, f))).ToList();
                if (found.Count == 0)
                    continue;
                var apps = found.Select(f => AppName(f, p.Path)).Where(n => n != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var busy = AppDataRules.IsLoggedOn(p.Sid) ? apps.Where(a => IsRunning(a, running)).ToList() : new List<string>();
                var names = string.Join("、", apps.Take(4)) + (apps.Count > 4 ? " 等 " + apps.Count + " 个软件" : "");
                var t = new DeepCleanTarget("chromium-cache:" + p.Sid, "其他软件 · 内置浏览器缓存",
                    names + "里内置浏览器的缓存，软件会自动重新生成。"
                    + (busy.Count > 0 ? string.Join("、", busy) + " 正在运行，清理时跳过。" : ""),
                    Path.Combine(p.Path, @"AppData"), DeepCleanKind.BrowserCache, TimeSpan.Zero, p);
                t.Folders.AddRange(found);
                list.Add(t);
            }
            return list;
        }

        /// <summary>一个账户 AppData（Roaming、Local）里的内嵌浏览器缓存文件夹。</summary>
        internal static List<string> Find(string profile, CancellationToken token)
        {
            var found = new List<string>();
            foreach (var part in AppDataParts)
            {
                var root = Path.Combine(profile, part);
                foreach (var top in Children(root))
                {
                    token.ThrowIfCancellationRequested();
                    if (SkipTop.Contains(Path.GetFileName(top)) || OldVersions.IsReparse(top))
                        continue;
                    Search(top, 0, found, token);
                }
            }
            return found;
        }

        private static void Search(string dir, int depth, List<string> found, CancellationToken token)
        {
            if (depth > MaxDepth)
                return;
            var children = Children(dir);
            var names = new HashSet<string>(children.Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
            var isLayout = IsLayout(dir, names);
            foreach (var child in children)
            {
                token.ThrowIfCancellationRequested();
                var name = Path.GetFileName(child);
                if (OldVersions.IsReparse(child))
                    continue;
                if (isLayout && CacheNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    found.Add(child);
                    continue; // 缓存里面不再往下找
                }
                if (!SkipInside.Contains(name))
                    Search(child, depth + 1, found, token);
            }
        }

        /// <summary>这一层是 Chromium 的布局：有 Code Cache 或 GPUCache，或者 Cache 里有 Cache_Data。</summary>
        private static bool IsLayout(string dir, ICollection<string> childNames) =>
            childNames.Contains("Code Cache") || childNames.Contains("GPUCache")
            || childNames.Contains("Cache") && Directory.Exists(Path.Combine(dir, "Cache", "Cache_Data"));

        /// <summary>删之前再查一次：名字对、在这个账户的 AppData 里、布局还在、不是联接。</summary>
        internal static bool IsCacheFolder(string folder, string profile)
        {
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(profile) || folder.Contains(".."))
                return false;
            var name = Path.GetFileName(folder.TrimEnd('\\'));
            if (!CacheNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                return false;
            var top = AppName(folder, profile);
            if (top == null || SkipTop.Contains(top.Split('\\')[0]))
                return false;
            var parent = Path.GetDirectoryName(folder.TrimEnd('\\'));
            if (parent == null || !Directory.Exists(folder) || OldVersions.IsReparse(folder))
                return false;
            var siblings = new HashSet<string>(Children(parent).Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
            return IsLayout(parent, siblings);
        }

        /// <summary>缓存属于哪个软件：AppData\Roaming 或 Local 下的第一层文件夹名。不在这两处返回 null。</summary>
        internal static string AppName(string folder, string profile)
        {
            foreach (var part in AppDataParts)
            {
                var root = Path.Combine(profile, part).TrimEnd('\\') + "\\";
                if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    continue;
                var rest = folder.Substring(root.Length);
                var cut = rest.IndexOf('\\');
                return cut <= 0 ? null : rest.Substring(0, cut);
            }
            return null;
        }

        /// <summary>有正在运行的程序路径里带着这个软件的文件夹名（例如 …\Feishu\Feishu.exe）。</summary>
        internal static bool IsRunning(string app, IEnumerable<string> running) =>
            running != null && running.Any(p => p.IndexOf("\\" + app + "\\", StringComparison.OrdinalIgnoreCase) >= 0);

        /// <summary>清理：账户登录着时，跳过正在运行的软件的缓存。</summary>
        internal static void Clean(DeepCleanTarget t, DateTime now, DeepCleanResult result, CancellationToken token)
        {
            var profile = t.Owner?.Path;
            var running = t.Owner != null && AppDataRules.IsLoggedOn(t.Owner.Sid) ? OldVersions.RunningPaths() : new List<string>();
            var skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in t.Folders)
            {
                token.ThrowIfCancellationRequested();
                if (!IsCacheFolder(folder, profile))
                    continue;
                var app = AppName(folder, profile);
                if (IsRunning(app, running))
                {
                    if (skipped.Add(app))
                        result.Errors.Add(t.Title + "：" + app + " 正在运行，已跳过");
                    continue;
                }
                DeepCleaner.DeleteFiles(folder, now, null, result, token);
            }
        }

        private static string[] Children(string dir)
        {
            try
            {
                return Directory.Exists(dir) ? Directory.GetDirectories(dir) : new string[0];
            }
            catch (Exception)
            {
                return new string[0];
            }
        }
    }
}
