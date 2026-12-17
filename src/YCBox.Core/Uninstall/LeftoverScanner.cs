using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using YCBox.Core.Startup;

namespace YCBox.Core.Uninstall
{
    public enum LeftoverKind
    {
        /// <summary>注册表键。</summary>
        RegistryKey,
        /// <summary>文件夹。</summary>
        Folder,
        /// <summary>快捷方式（.lnk 文件）。</summary>
        Shortcut,
    }

    /// <summary>卸载后找到的一条残留。</summary>
    public sealed class Leftover
    {
        public LeftoverKind Kind { get; internal set; }

        /// <summary>文件路径，或注册表编辑器里看到的完整键路径。</summary>
        public string Path { get; internal set; }

        /// <summary>把握程度：每条线索加减分，4 分以上算“很可能是残留”。</summary>
        public int Score { get; internal set; }

        /// <summary>很可能是残留（默认勾选）；否则要用户自己确认。</summary>
        public bool Likely => Score >= LeftoverScanner.LikelyScore;

        /// <summary>为什么认为它是残留（给用户看）。</summary>
        public string Reason { get; internal set; }

        /// <summary>文件夹大小（字节）。</summary>
        public long SizeBytes { get; internal set; }

        /// <summary>它属于哪个软件（一次扫描多个软件时用来分组）。</summary>
        public InstalledApp App { get; internal set; }

        internal RegistryHive Hive { get; set; }
        internal RegistryView View { get; set; }
        internal string SubKey { get; set; }

        /// <summary>软件登记的安装位置本身（可以不在常见位置）。</summary>
        internal bool IsInstallLocation { get; set; }

        /// <summary>软件的卸载登记（Uninstall 下的键）。</summary>
        internal bool IsUninstallEntry { get; set; }

        public override string ToString() => Kind + " " + Score + " " + Path;
    }

    /// <summary>
    /// 卸载后的残留扫描：安装文件夹、AppData / ProgramData / Program Files 里同名的文件夹、
    /// 注册表 Software 下同名的键、指向安装位置的快捷方式、还留着的卸载登记。
    /// 只读，不改动任何东西。
    /// </summary>
    public static class LeftoverScanner
    {
        internal const int LikelyScore = 4;
        private const int MinScore = 2;

        private static readonly Regex Guid = new Regex(@"^\{?[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}\}?(_is1)?$", RegexOptions.IgnoreCase);

        /// <summary>
        /// 一次扫描几个刚卸载的软件（批量卸载之后）。同一个文件夹或注册表键可能被几个软件都认出来
        /// （同一家厂商的软件），只留一条，算在把握最大的那个软件名下。
        /// </summary>
        public static List<Leftover> ScanMany(IList<InstalledApp> apps, IEnumerable<InstalledApp> allApps, CancellationToken cancel = default(CancellationToken))
        {
            var all = allApps.ToList();
            var results = new List<KeyValuePair<InstalledApp, List<Leftover>>>();
            foreach (var app in apps)
            {
                cancel.ThrowIfCancellationRequested();
                results.Add(new KeyValuePair<InstalledApp, List<Leftover>>(app, Scan(app, all, cancel)));
            }
            return Merge(results);
        }

        internal static List<Leftover> Merge(IEnumerable<KeyValuePair<InstalledApp, List<Leftover>>> results)
        {
            var byPath = new Dictionary<string, Leftover>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (var result in results)
            {
                foreach (var item in result.Value)
                {
                    item.App = result.Key;
                    var key = (item.Path ?? "").TrimEnd('\\');
                    if (!byPath.TryGetValue(key, out var existing))
                    {
                        byPath[key] = item;
                        order.Add(key);
                    }
                    else if (item.Score > existing.Score)
                        byPath[key] = item;
                }
            }
            return order.Select(k => byPath[k]).ToList();
        }

        public static List<Leftover> Scan(InstalledApp app, IEnumerable<InstalledApp> allApps, CancellationToken cancel = default(CancellationToken))
        {
            var profile = new Profile(app, allApps);
            var found = new List<Leftover>();

            // 1. 卸载登记还在（卸载程序没删干净，或者卸载程序已经不在了）
            if (app.StillRegistered())
            {
                found.Add(new Leftover
                {
                    Kind = LeftoverKind.RegistryKey,
                    Path = app.RegistryPath,
                    Hive = app.Hive,
                    View = app.View,
                    SubKey = InstalledApp.UninstallPath + "\\" + app.KeyName,
                    Score = 20,
                    IsUninstallEntry = true,
                    Reason = "软件在“程序和功能”里的登记还在，删掉后列表里就不会再出现它。",
                });
            }

            // 2. 安装文件夹本身
            if (app.InstallLocation != null && Directory.Exists(app.InstallLocation)
                && LeftoverRules.IsDeletableFolder(app.InstallLocation, installLocation: true) && !profile.UsedByOthers(app.InstallLocation))
            {
                found.Add(new Leftover
                {
                    Kind = LeftoverKind.Folder,
                    Path = app.InstallLocation,
                    Score = 8,
                    IsInstallLocation = true,
                    Reason = "这是软件登记的安装文件夹，卸载后还留着。",
                });
            }

            cancel.ThrowIfCancellationRequested();
            foreach (var root in LeftoverRules.FolderRoots)
            {
                cancel.ThrowIfCancellationRequested();
                ScanFolder(root, 0, profile, found);
            }

            cancel.ThrowIfCancellationRequested();
            foreach (var source in RegistrySources())
                ScanRegistry(source, profile, found);

            cancel.ThrowIfCancellationRequested();
            ScanShortcuts(profile, found);

            return Tidy(found, cancel);
        }

        // ---- 文件夹 ----

        private static void ScanFolder(string dir, int level, Profile profile, List<Leftover> found)
        {
            string[] children;
            try
            {
                children = Directory.GetDirectories(dir);
            }
            catch (Exception)
            {
                return;
            }
            foreach (var child in children)
            {
                var name = Path.GetFileName(child);
                if (!IsPlainFolder(child))
                    continue;
                var descend = level == 0 && profile.IsPublisher(name) && !LeftoverRules.NoDescend.Contains(name);
                if (LeftoverRules.NameBlacklist.Contains(name) || LeftoverRules.IsSharedRoot(child))
                {
                    // 公共的厂商文件夹（例如 AppData\Tencent）本身不碰，但可以进去找这个软件自己的文件夹
                    if (descend && !LeftoverRules.IsSharedRoot(child))
                        ScanFolder(child, 1, profile, found);
                    continue;
                }
                if (found.Any(f => f.Kind == LeftoverKind.Folder && string.Equals(f.Path, child, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var score = profile.ScoreName(name, Path.GetFileName(dir), level, out var reason);
                if (score != null)
                {
                    if (score >= MinScore && !profile.UsedByOthers(child))
                    {
                        found.Add(new Leftover { Kind = LeftoverKind.Folder, Path = child, Score = score.Value, Reason = reason });
                    }
                    continue;
                }
                // 厂商文件夹：往里看一层，找这个软件自己的文件夹
                if (descend)
                    ScanFolder(child, 1, profile, found);
            }
        }

        private static bool IsPlainFolder(string path)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                return (attributes & FileAttributes.ReparsePoint) == 0 && (attributes & FileAttributes.System) == 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ---- 注册表 ----

        private sealed class RegistrySource
        {
            public RegistryHive Hive;
            public RegistryView View;
            public string Path;
        }

        private static IEnumerable<RegistrySource> RegistrySources()
        {
            var main = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;
            yield return new RegistrySource { Hive = RegistryHive.CurrentUser, View = main, Path = "Software" };
            yield return new RegistrySource { Hive = RegistryHive.LocalMachine, View = main, Path = "Software" };
            if (Environment.Is64BitOperatingSystem)
            {
                // 32 位视图的 HKLM\Software 就是 WOW6432Node
                yield return new RegistrySource { Hive = RegistryHive.LocalMachine, View = RegistryView.Registry32, Path = "Software" };
                yield return new RegistrySource { Hive = RegistryHive.CurrentUser, View = main, Path = @"Software\Wow6432Node" };
            }
        }

        private static void ScanRegistry(RegistrySource source, Profile profile, List<Leftover> found)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(source.Hive, source.View))
                using (var software = root.OpenSubKey(source.Path))
                {
                    if (software != null)
                        ScanKey(software, source, source.Path, 0, profile, found);
                }
            }
            catch (Exception)
            {
            }
        }

        private static void ScanKey(RegistryKey parent, RegistrySource source, string parentPath, int level, Profile profile, List<Leftover> found)
        {
            string[] names;
            try
            {
                names = parent.GetSubKeyNames();
            }
            catch (Exception)
            {
                return;
            }
            foreach (var name in names)
            {
                var publisher = level == 0 && profile.IsPublisher(name) && !LeftoverRules.NoDescend.Contains(name);
                var blacklisted = LeftoverRules.NameBlacklist.Contains(name);
                if (blacklisted && !publisher)
                    continue;
                var subPath = parentPath + "\\" + name;
                string reason = null;
                var score = blacklisted ? null : profile.ScoreName(name, Path.GetFileName(parentPath), level, out reason);
                if (score == null && level == 0 && !publisher)
                    continue;

                RegistryKey key;
                try
                {
                    key = parent.OpenSubKey(name);
                }
                catch (Exception)
                {
                    continue;
                }
                if (key == null)
                    continue;
                using (key)
                {
                    // 厂商键本身（例如 Software\Tencent）不当残留，只往里看
                    var explicitLink = !(publisher && score == null) && profile.MentionsInstallLocation(key);
                    if (score != null || explicitLink)
                    {
                        var total = (score ?? 0) + (explicitLink ? 4 : 0);
                        if (explicitLink && score == null)
                            reason = "注册表里记录着这个软件的安装位置。";
                        else if (explicitLink)
                            reason += "里面还记录着它的安装位置。";
                        if (total >= MinScore && !profile.MentionsOtherApps(key))
                        {
                            found.Add(new Leftover
                            {
                                Kind = LeftoverKind.RegistryKey,
                                Path = KeyDisplayPath(source.Hive, source.View, subPath),
                                Hive = source.Hive,
                                View = source.View,
                                SubKey = subPath,
                                Score = total,
                                Reason = reason,
                            });
                        }
                        continue;
                    }
                    if (level == 0)
                        ScanKey(key, source, subPath, 1, profile, found);
                }
            }
        }

        internal static string KeyDisplayPath(RegistryHive hive, RegistryView view, string subPath)
        {
            var root = hive == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";
            if (hive == RegistryHive.LocalMachine && view == RegistryView.Registry32 && Environment.Is64BitOperatingSystem
                && subPath.StartsWith("Software\\", StringComparison.OrdinalIgnoreCase))
                subPath = @"Software\WOW6432Node\" + subPath.Substring(9);
            return root + "\\" + subPath;
        }

        // ---- 快捷方式 ----

        private static void ScanShortcuts(Profile profile, List<Leftover> found)
        {
            var places = new[]
            {
                Tuple.Create(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), false),
                Tuple.Create(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), false),
                Tuple.Create(Environment.GetFolderPath(Environment.SpecialFolder.Programs), true),
                Tuple.Create(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), true),
                Tuple.Create(Environment.GetFolderPath(Environment.SpecialFolder.Startup), false),
                Tuple.Create(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), false),
            };
            foreach (var place in places)
            {
                if (string.IsNullOrEmpty(place.Item1) || !Directory.Exists(place.Item1))
                    continue;
                IEnumerable<string> files;
                try
                {
                    files = place.Item2
                        ? Directory.EnumerateFiles(place.Item1, "*.lnk", SearchOption.AllDirectories).Take(5000).ToList()
                        : Directory.EnumerateFiles(place.Item1, "*.lnk").ToList();
                }
                catch (Exception)
                {
                    continue;
                }
                foreach (var file in files)
                {
                    if (!ShellLink.TryRead(file, out var target, out _) || string.IsNullOrEmpty(target))
                        continue;
                    var name = Path.GetFileNameWithoutExtension(file);
                    var targetMissing = !File.Exists(target) && !Directory.Exists(target);
                    int score;
                    string reason;
                    if (profile.App.InstallLocation != null && AppScanner.IsUnder(target, profile.App.InstallLocation) && !profile.UsedByOthers(target))
                    {
                        score = targetMissing ? 8 : 6;
                        reason = "快捷方式指向这个软件的安装文件夹。";
                    }
                    else if (targetMissing && LeftoverRules.Match(name, profile.ProductNames) == 0)
                    {
                        score = 3;
                        reason = "快捷方式和软件同名，指向的程序已经不在了。";
                    }
                    else
                        continue;
                    found.Add(new Leftover { Kind = LeftoverKind.Shortcut, Path = file, Score = score, Reason = reason });
                }
            }
        }

        // ---- 整理 ----

        private static List<Leftover> Tidy(List<Leftover> found, CancellationToken cancel)
        {
            var result = new List<Leftover>();
            foreach (var item in found.Where(f => f.Score >= MinScore))
            {
                // 同一条重复出现（例如 HKCU 和 HKCU\Wow6432Node 指向同一处）只留分高的
                if (result.Any(r => r.Kind == item.Kind && string.Equals(r.Path, item.Path, StringComparison.OrdinalIgnoreCase)))
                    continue;
                // 外层已经“很可能是残留”，里面的就不用单独列了
                var outer = found.Any(o => o != item && o.Likely && SameFamily(o, item) && IsInside(item, o));
                if (outer)
                    continue;
                result.Add(item);
            }
            foreach (var item in result.Where(r => r.Kind == LeftoverKind.Folder))
            {
                cancel.ThrowIfCancellationRequested();
                item.SizeBytes = FolderSize(item.Path);
            }
            return result
                .OrderByDescending(r => r.Likely)
                .ThenBy(r => r.Kind == LeftoverKind.Folder ? 0 : r.Kind == LeftoverKind.Shortcut ? 1 : 2)
                .ThenByDescending(r => r.Score)
                .ThenBy(r => r.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static bool SameFamily(Leftover a, Leftover b) =>
            (a.Kind == LeftoverKind.RegistryKey) == (b.Kind == LeftoverKind.RegistryKey) &&
            (a.Kind != LeftoverKind.RegistryKey || (a.Hive == b.Hive && a.View == b.View));

        private static bool IsInside(Leftover inner, Leftover outer)
        {
            var o = outer.Kind == LeftoverKind.RegistryKey ? outer.SubKey : outer.Path;
            var i = inner.Kind == LeftoverKind.RegistryKey ? inner.SubKey : inner.Path;
            return i.Length > o.Length && i.StartsWith(o.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        internal static long FolderSize(string path)
        {
            long total = 0;
            var count = 0;
            var stack = new Stack<string>();
            stack.Push(path);
            while (stack.Count > 0 && count < 200000)
            {
                var dir = stack.Pop();
                try
                {
                    foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                    {
                        count++;
                        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;
                        if (entry is FileInfo file)
                            total += file.Length;
                        else
                            stack.Push(entry.FullName);
                    }
                }
                catch (Exception)
                {
                }
            }
            return total;
        }

        // ---- 软件的名字、厂商、别的软件 ----

        internal sealed class Profile
        {
            private readonly List<OtherApp> _others;

            public Profile(InstalledApp app, IEnumerable<InstalledApp> allApps)
            {
                App = app;
                ProductNames = ProductNamesOf(app);
                PublisherNames = PublisherNamesOf(app);
                _others = (allApps ?? Enumerable.Empty<InstalledApp>())
                    .Where(a => a != null && a.Key != app.Key)
                    .Select(a => new OtherApp(a))
                    .ToList();
            }

            public InstalledApp App { get; }
            public List<string> ProductNames { get; }
            public List<string> PublisherNames { get; }

            public bool IsPublisher(string name) => LeftoverRules.Match(name, PublisherNames) == 0;

            /// <summary>
            /// 按名字打分（null 表示名字对不上）。规则：名字一致 +2、差一个字 +1、只是包含 −2；
            /// 直接在查找位置下 +2，在厂商文件夹里 0 但厂商对上 +4；名字其实是厂商名 −2；名字笼统 −3；
            /// 别的软件也叫这个名字 −2（别的软件名字完全一致而这个软件只是相近：不列出）。
            /// </summary>
            public int? ScoreName(string name, string parentName, int level, out string reason)
            {
                reason = null;
                var match = LeftoverRules.Match(name, ProductNames);
                if (match < 0)
                    return null;

                var score = match == 0 ? 2 : match == 1 ? 1 : -2;
                score += 2 - level * 2;
                var publisherParent = level > 0 && IsPublisher(parentName);
                if (publisherParent)
                    score += 4;
                if (IsPublisher(name) && !ProductNames.Any(p => PublisherNames.Contains(p)))
                    score -= 2;
                if (LeftoverRules.QuestionableNames.Contains(name))
                    score -= 3;

                var otherBest = _others.Select(o => LeftoverRules.Match(name, o.ProductNames)).Where(m => m >= 0).DefaultIfEmpty(-1).Min();
                if (otherBest >= 0)
                {
                    if (otherBest < match || (otherBest == 0 && match == 0))
                        return null; // 更像别的软件的，或者两个软件同名：不碰
                    score -= 2;
                }

                if (match <= 1)
                    reason = publisherParent ? "在“" + parentName + "”文件夹下，名字和软件一致。" : "名字和软件一致。";
                else
                    reason = "名字和软件相近，请确认。";
                return score;
            }

            /// <summary>这个位置里装着别的软件，或者在别的软件的安装文件夹里。</summary>
            public bool UsedByOthers(string path)
            {
                foreach (var other in _others)
                {
                    foreach (var p in other.Paths)
                    {
                        if (AppScanner.IsUnder(p, path) || AppScanner.IsUnder(path, p))
                            return true;
                    }
                }
                return false;
            }

            public bool MentionsInstallLocation(RegistryKey key)
            {
                var location = App.InstallLocation;
                if (string.IsNullOrEmpty(location) || location.Length < 8)
                    return false;
                return Values(key).Any(v => v.IndexOf(location, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            public bool MentionsOtherApps(RegistryKey key)
            {
                var own = App.InstallLocation;
                var values = Values(key).ToList();
                if (values.Count == 0)
                    return false;
                foreach (var other in _others)
                {
                    var location = other.App.InstallLocation;
                    if (string.IsNullOrEmpty(location) || location.Length < 8)
                        continue;
                    if (own != null && (AppScanner.IsUnder(location, own) || AppScanner.IsUnder(own, location)))
                        continue;
                    if (values.Any(v => v.IndexOf(location, StringComparison.OrdinalIgnoreCase) >= 0))
                        return true;
                }
                return false;
            }

            private static IEnumerable<string> Values(RegistryKey key)
            {
                string[] names;
                try
                {
                    names = key.GetValueNames();
                }
                catch (Exception)
                {
                    yield break;
                }
                foreach (var n in names.Take(200))
                {
                    object value;
                    try
                    {
                        value = key.GetValue(n);
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (value is string s)
                        yield return s;
                    else if (value is string[] many)
                        foreach (var m in many)
                            yield return m;
                }
            }
        }

        private sealed class OtherApp
        {
            public OtherApp(InstalledApp app)
            {
                App = app;
                ProductNames = ProductNamesOf(app);
                Paths = new[] { app.InstallLocation, Dir(app.IconFile), Dir(app.UninstallerFile) }
                    .Where(p => p != null && !LeftoverRules.IsSharedRoot(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            public InstalledApp App { get; }
            public List<string> ProductNames { get; }
            public List<string> Paths { get; }
        }

        private static string Dir(string file)
        {
            if (string.IsNullOrEmpty(file) || !Path.IsPathRooted(file))
                return null;
            try
            {
                return Path.GetDirectoryName(file);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// 软件的各种叫法：显示名（去掉版本号、去掉厂商前缀）、安装文件夹名、卸载程序所在文件夹名、
        /// 注册表登记名。中文名的软件，文件夹和注册表多半用英文名，所以后几种很重要。
        /// </summary>
        internal static List<string> ProductNamesOf(InstalledApp app)
        {
            var names = new List<string>();
            var display = LeftoverRules.Normalize(app.Name);
            names.Add(display);
            var publisher = LeftoverRules.NormalizeCompany(app.Publisher);
            if (publisher.Length >= 3 && display.StartsWith(publisher + " ", StringComparison.Ordinal))
                names.Add(display.Substring(publisher.Length + 1).Trim());

            var location = app.InstallLocation;
            if (location != null && !LeftoverRules.IsSharedRoot(location))
                names.Add(LeftoverRules.Normalize(Path.GetFileName(location)));
            var uninstallerDir = Dir(app.UninstallerFile);
            if (uninstallerDir != null && !LeftoverRules.IsSharedRoot(uninstallerDir)
                && (location == null || AppScanner.IsUnder(uninstallerDir, location)))
                names.Add(LeftoverRules.Normalize(Path.GetFileName(uninstallerDir)));
            var keyName = app.KeyName ?? "";
            if (keyName.EndsWith("_is1", StringComparison.OrdinalIgnoreCase))
                keyName = keyName.Substring(0, keyName.Length - 4);
            if (keyName.Length > 0 && !Guid.IsMatch(app.KeyName ?? "") && !keyName.All(char.IsDigit))
                names.Add(LeftoverRules.Normalize(keyName));

            var publisherNames = PublisherNamesOf(app);
            return names
                .Where(n => !string.IsNullOrEmpty(n))
                .Where(n => !LeftoverRules.NameBlacklist.Contains(n) && !LeftoverRules.QuestionableNames.Contains(n))
                .Where(n => !publisherNames.Contains(n) || n == display)
                .Distinct()
                .ToList();
        }

        /// <summary>厂商的叫法：登记的厂商名（去掉“有限公司”“Inc.”等），以及安装在 Program Files\厂商\软件 时的厂商文件夹名。</summary>
        internal static List<string> PublisherNamesOf(InstalledApp app)
        {
            var names = new List<string>();
            var publisher = LeftoverRules.NormalizeCompany(app.Publisher);
            if (publisher.Length > 0)
            {
                names.Add(publisher);
                var first = publisher.Split(' ')[0];
                if (first.Length >= 4)
                    names.Add(first);
            }
            // 装在 Program Files\厂商\软件 这种位置时，厂商文件夹名也算
            var parent = Dir(app.InstallLocation);
            if (parent != null && !LeftoverRules.IsSharedRoot(parent) && LeftoverRules.FolderRoots.Any(r => AppScanner.IsUnder(parent, r)))
                names.Add(LeftoverRules.Normalize(Path.GetFileName(parent)));
            return names.Where(n => n.Length > 0 && !LeftoverRules.GenericContainers.Contains(n)).Distinct().ToList();
        }
    }
}
