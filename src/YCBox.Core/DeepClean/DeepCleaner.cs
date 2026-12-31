using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace YCBox.Core.DeepClean
{
    /// <summary>怎么清这一项。</summary>
    public enum DeepCleanKind
    {
        /// <summary>删文件夹里超过一定时间没改过的文件，再删掉空文件夹（临时文件）。</summary>
        OldFiles,

        /// <summary>Windows 更新下载缓存：先停更新服务，删完再按原状态启动。</summary>
        UpdateCache,

        /// <summary>软件的旧版本文件夹（见 <see cref="OldVersions"/>）：整个文件夹删掉。</summary>
        OldVersions,

        /// <summary>系统组件（WinSxS）：交给 DISM 清理被新补丁替换掉的旧组件。</summary>
        ComponentStore,

        /// <summary>软件数据（见 <see cref="AppDataRules"/>）：删 Folders 里每个文件夹中的文件。</summary>
        AppData,

        /// <summary>下载文件夹里的安装程序：删 FilePaths 里列出的文件。</summary>
        Downloads,

        /// <summary>没写规则的软件的内嵌浏览器缓存（见 <see cref="ChromiumCaches"/>）：删 Folders 里每个缓存文件夹中的文件。</summary>
        BrowserCache,

        /// <summary>只供参考：只显示大小和后果，不能勾选，也永远不删。</summary>
        Info,
    }

    /// <summary>深度清理里的一项：一个文件夹，属于哪个账户（系统项为 null），扫出来多大。</summary>
    public sealed class DeepCleanTarget
    {
        public DeepCleanTarget(string id, string title, string description, string root, DeepCleanKind kind, TimeSpan minAge, UserProfile owner = null)
        {
            Id = id;
            Title = title;
            Description = description;
            Root = root;
            Kind = kind;
            MinAge = minAge;
            Owner = owner;
        }

        public string Id { get; }
        public string Title { get; }
        public string Description { get; }

        /// <summary>OldFiles、UpdateCache：清理这个文件夹；OldVersions：规则所在位置（只用于日志）。</summary>
        public string Root { get; }

        /// <summary>OldVersions：要整个删掉的版本文件夹；AppData：要清空的文件夹。</summary>
        public List<string> Folders { get; } = new List<string>();

        /// <summary>Downloads：要删的文件。</summary>
        public List<string> FilePaths { get; } = new List<string>();

        /// <summary>只供参考的项目不能勾选。</summary>
        public bool IsInfo => Kind == DeepCleanKind.Info;
        public DeepCleanKind Kind { get; }

        /// <summary>修改时间比这还新的文件不动（可能正在用）。</summary>
        public TimeSpan MinAge { get; }

        /// <summary>属于哪个账户；系统项为 null。</summary>
        public UserProfile Owner { get; }

        public long Bytes { get; internal set; }
        public int Files { get; internal set; }

        /// <summary>大小要清完才知道的项目（系统组件）：用这句话代替大小，如“2 个旧组件包”。</summary>
        public string SizeNote { get; internal set; }

        /// <summary>扫完是否默认勾选；耗时很长的项目默认不勾。</summary>
        public bool CheckedByDefault { get; internal set; } = true;

        /// <summary>扫出了要清的东西。</summary>
        public bool HasContent => Bytes > 0 || SizeNote != null;

        /// <summary>AppData：生成这一项的规则。</summary>
        public AppDataRule Rule { get; internal set; }

        /// <summary>扫描时发现软件正在运行（如“微信”），清理时会跳过这一项。</summary>
        public string RunningApp { get; internal set; }
    }

    /// <summary>一次清理的结果。</summary>
    public sealed class DeepCleanResult
    {
        public long FreedBytes { get; internal set; }
        public int DeletedFiles { get; internal set; }

        /// <summary>正在使用、没权限等原因没删掉的文件数。</summary>
        public int SkippedFiles { get; internal set; }

        public List<string> Errors { get; } = new List<string>();

        /// <summary>用户中途停止了，后面的项目没有清理。</summary>
        public bool Cancelled { get; internal set; }
    }

    /// <summary>
    /// 深度清理：扫描所有账户（不只是当前登录的账户）的临时文件，以及 Windows 更新下载缓存。
    /// 只删规则里写明的文件夹里的文件；不跟随联接和符号链接；删不掉的跳过。
    /// </summary>
    public static class DeepCleaner
    {
        internal static readonly TimeSpan TempMinAge = TimeSpan.FromDays(1);
        private static readonly string[] UpdateServices = { "wuauserv", "bits" };

        public static string LogPath => AppPaths.Data("deepclean.log");

        /// <summary>列出要扫描的项目（还没算大小）。</summary>
        public static List<DeepCleanTarget> Targets(IEnumerable<UserProfile> profiles)
        {
            var list = new List<DeepCleanTarget>();
            foreach (var p in profiles)
            {
                list.Add(new DeepCleanTarget("temp:" + p.Sid, "临时文件", "软件运行时留下的临时文件。不动一天内新建的和正在使用的。",
                    Path.Combine(p.Path, @"AppData\Local\Temp"), DeepCleanKind.OldFiles, TempMinAge, p));
            }
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            list.Add(new DeepCleanTarget("windows-temp", "系统临时文件", "Windows 和系统服务留下的临时文件。不动一天内新建的和正在使用的。",
                Path.Combine(windows, "Temp"), DeepCleanKind.OldFiles, TempMinAge));
            list.Add(new DeepCleanTarget("update-cache", "Windows 更新下载缓存", "已经下载过的更新安装包。清理时会暂停更新服务，之后自动恢复。",
                Path.Combine(windows, @"SoftwareDistribution\Download"), DeepCleanKind.UpdateCache, TimeSpan.Zero));
            return list;
        }

        /// <summary>全部项目：每个账户的临时文件、系统项、各软件的旧版本（还没算大小）。</summary>
        public static List<DeepCleanTarget> AllTargets(IList<UserProfile> profiles, CancellationToken token = default(CancellationToken))
        {
            var list = Targets(profiles);
            var installed = OldVersions.InstalledVersions();
            var running = OldVersions.RunningPaths();
            token.ThrowIfCancellationRequested();
            var apps = AppDataRules.Targets(profiles, installed, running);
            // 整个文件夹已经算在软件数据里（如微信 3.x 的插件）时，旧版本规则不再重复列出
            var covered = apps.SelectMany(t => t.Folders).Select(f => f.TrimEnd('\\') + "\\").ToList();
            list.AddRange(OldVersions.Targets(profiles, installed, running)
                .Where(t => !t.Folders.Any(f => covered.Any(c => f.StartsWith(c, StringComparison.OrdinalIgnoreCase)))));
            list.AddRange(apps);
            list.AddRange(ChromiumCaches.Targets(profiles, running, token));
            token.ThrowIfCancellationRequested();
            list.AddRange(DownloadInstallers.Targets(profiles, DateTime.Now));
            list.AddRange(DownloadInstallers.BigFileTargets(profiles, DateTime.Now));
            list.AddRange(SystemHints.Targets());
            return list;
        }

        /// <summary>系统组件一项（分析结果显示不值得清时返回 null）。</summary>
        public static DeepCleanTarget ComponentTarget(ComponentStoreInfo info)
        {
            if (info == null || !info.WorthCleaning)
                return null;
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return new DeepCleanTarget("component-store", "系统组件旧版本",
                "被新补丁替换掉的旧系统文件（WinSxS），由系统自带的 DISM 清理。机械硬盘上可能要半小时以上，期间不要关机。",
                Path.Combine(windows, "WinSxS"), DeepCleanKind.ComponentStore, TimeSpan.Zero)
            {
                SizeNote = info.ReclaimablePackages > 0 ? info.ReclaimablePackages + " 个旧组件包" : "可以清理",
                CheckedByDefault = false,
            };
        }

        /// <summary>算每一项能清多大（只读）。</summary>
        public static void Measure(IEnumerable<DeepCleanTarget> targets, DateTime now, CancellationToken token, IProgress<string> progress = null)
        {
            foreach (var t in targets.Where(t => t.Kind != DeepCleanKind.ComponentStore))
            {
                token.ThrowIfCancellationRequested();
                progress?.Report(t.Owner != null ? "正在统计 " + t.Owner.Name + " 的" + t.Title + "…" : "正在统计" + t.Title + "…");
                if (t.Kind == DeepCleanKind.Info)
                {
                    SystemHints.Measure(t, token);
                    continue;
                }
                long bytes = 0;
                var files = 0;
                IEnumerable<FileInfo> files_;
                if (t.Kind == DeepCleanKind.OldVersions)
                    files_ = t.Folders.Where(d => OldVersions.IsDeletable(d, t.Owner?.Path)).SelectMany(d => AllFiles(d, token));
                else if (t.Kind == DeepCleanKind.Downloads)
                    files_ = t.FilePaths.Where(f => DownloadInstallers.IsAllowed(t, f, now)).Select(f => new FileInfo(f)).Where(f => f.Exists);
                else if (t.Kind == DeepCleanKind.BrowserCache)
                    files_ = t.Folders.Where(d => ChromiumCaches.IsCacheFolder(d, t.Owner?.Path)).SelectMany(d => Walk(d, now, null, token));
                else if (t.Kind == DeepCleanKind.AppData)
                    files_ = t.Folders.Where(d => AppDataRules.IsRuleFolder(d, t.Rule, t.Owner?.Path)).SelectMany(d => Walk(d, now - t.MinAge, t.Rule.FilePattern, token));
                else
                    files_ = EligibleFiles(t.Root, now - t.MinAge, token);
                foreach (var f in files_)
                {
                    try
                    {
                        bytes += f.Length;
                        files++;
                    }
                    catch (Exception)
                    {
                    }
                }
                t.Bytes = bytes;
                t.Files = files;
            }
        }

        /// <summary>清理选中的项目，每一项写一行日志到 Data\deepclean.log。中途停止时不抛异常，返回已经清理的部分。</summary>
        public static DeepCleanResult Clean(IEnumerable<DeepCleanTarget> targets, DateTime now, CancellationToken token, IProgress<string> progress = null)
        {
            var result = new DeepCleanResult();
            var log = new StringBuilder();
            log.AppendLine("==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " 深度清理");
            // 系统组件最慢，放到最后
            // 只供参考的项目永远不删
            foreach (var t in targets.Where(t => !t.IsInfo).OrderBy(t => t.Kind == DeepCleanKind.ComponentStore))
            {
                if (token.IsCancellationRequested)
                {
                    result.Cancelled = true;
                    break;
                }
                progress?.Report(t.Owner != null ? "正在清理 " + t.Owner.Name + " 的" + t.Title + "…" : "正在清理" + t.Title + "…");
                var before = result.FreedBytes;
                var deletedBefore = result.DeletedFiles;
                try
                {
                    if (t.Kind == DeepCleanKind.UpdateCache)
                        CleanUpdateCache(t, now, result, token);
                    else if (t.Kind == DeepCleanKind.OldVersions)
                        CleanOldVersions(t, result, token);
                    else if (t.Kind == DeepCleanKind.AppData)
                        AppDataRules.Clean(t, now, result, token);
                    else if (t.Kind == DeepCleanKind.Downloads)
                        DownloadInstallers.Clean(t, now, result, token);
                    else if (t.Kind == DeepCleanKind.BrowserCache)
                        ChromiumCaches.Clean(t, now, result, token);
                    else if (t.Kind == DeepCleanKind.ComponentStore)
                        result.FreedBytes += ComponentStore.Cleanup(token,
                            progress == null ? null : new Progress<int>(p => progress.Report("正在清理系统组件 " + p + "%（不要关机）…")));
                    else
                        CleanFolder(t.Root, now - t.MinAge, result, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    result.Cancelled = true; // 已删掉的照样记进日志，下一轮循环开头退出
                }
                catch (Exception ex)
                {
                    result.Errors.Add(t.Title + "：" + ex.Message);
                }
                log.AppendLine(string.Format("{0}\t{1}\t{2} 个文件\t{3:N0} 字节\t{4}",
                    t.Owner?.Name ?? "系统", t.Title, result.DeletedFiles - deletedBefore, result.FreedBytes - before, t.Root));
            }
            if (result.Cancelled)
                log.AppendLine("用户中途停止");
            log.AppendLine(string.Format("合计 {0} 个文件，{1:N0} 字节；跳过 {2} 个", result.DeletedFiles, result.FreedBytes, result.SkippedFiles));
            WriteLog(log.ToString());
            return result;
        }

        private static void CleanUpdateCache(DeepCleanTarget t, DateTime now, DeepCleanResult result, CancellationToken token)
        {
            var stopped = new List<ServiceController>();
            try
            {
                foreach (var name in UpdateServices)
                {
                    var sc = new ServiceController(name);
                    try
                    {
                        if (sc.Status == ServiceControllerStatus.Stopped)
                        {
                            sc.Dispose();
                            continue;
                        }
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                        stopped.Add(sc);
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is System.ServiceProcess.TimeoutException)
                    {
                        sc.Dispose();
                        // 停不下来（正在安装更新）：这次不清，免得删到正在用的文件
                        throw new InvalidOperationException("Windows 更新正在工作，等更新装完再清理");
                    }
                }
                CleanFolder(t.Root, now - t.MinAge, result, token);
            }
            finally
            {
                foreach (var sc in stopped)
                {
                    try
                    {
                        sc.Start();
                    }
                    catch (Exception)
                    {
                    }
                    sc.Dispose();
                }
            }
        }

        /// <summary>整个删掉旧版本文件夹；删前再查一次有没有程序正从里面运行。</summary>
        private static void CleanOldVersions(DeepCleanTarget t, DeepCleanResult result, CancellationToken token)
        {
            var running = OldVersions.RunningPaths();
            foreach (var dir in t.Folders)
            {
                token.ThrowIfCancellationRequested();
                if (!OldVersions.IsDeletable(dir, t.Owner?.Path) || !Directory.Exists(dir))
                    continue;
                var prefix = dir.TrimEnd('\\') + "\\";
                if (running.Any(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    result.Errors.Add(t.Title + "：" + Path.GetFileName(dir) + " 正在运行，已跳过");
                    continue;
                }
                // 允许删的范围是上一级（版本文件夹本身也要删掉）；路径上有联接就整个不删
                var trusted = SafeDelete.TrustedRoot(Path.GetDirectoryName(dir));
                if (trusted == null || SafeDelete.TrustedRoot(dir) == null)
                {
                    result.Errors.Add(t.Title + "：" + Path.GetFileName(dir) + " 的路径经过联接，已跳过");
                    continue;
                }
                DeleteTree(new DirectoryInfo(dir), trusted, result, token);
            }
        }

        /// <summary>
        /// 删整个文件夹：不进入联接（只删联接本身）；删不掉的文件跳过，文件夹留着。
        /// 每个文件都按句柄确认实际在 <paramref name="trustedRoot"/> 里面才删。
        /// </summary>
        internal static void DeleteTree(DirectoryInfo dir, string trustedRoot, DeepCleanResult result, CancellationToken token)
        {
            FileInfo[] files;
            DirectoryInfo[] subs;
            try
            {
                files = dir.GetFiles();
                subs = dir.GetDirectories();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                result.SkippedFiles++;
                return;
            }
            foreach (var f in files)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var size = (f.Attributes & FileAttributes.ReparsePoint) != 0 ? 0 : f.Length;
                    if (!SafeDelete.Delete(f.FullName, trustedRoot))
                    {
                        result.SkippedFiles++;
                        continue;
                    }
                    result.FreedBytes += size;
                    result.DeletedFiles++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                {
                    result.SkippedFiles++;
                }
            }
            foreach (var s in subs)
            {
                try
                {
                    if ((s.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        SafeDelete.Delete(s.FullName, trustedRoot); // 只删联接本身
                        continue;
                    }
                }
                catch (Exception)
                {
                    continue;
                }
                DeleteTree(s, trustedRoot, result, token);
            }
            SafeDelete.Delete(dir.FullName, trustedRoot); // 空了才删得掉
        }

        /// <summary>文件夹里所有文件（不进入联接）。</summary>
        internal static IEnumerable<FileInfo> AllFiles(string root, CancellationToken token)
        {
            var stack = new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(root));
            while (stack.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var dir = stack.Pop();
                FileInfo[] files;
                DirectoryInfo[] subs;
                try
                {
                    files = dir.GetFiles();
                    subs = dir.GetDirectories();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                {
                    continue;
                }
                foreach (var f in files)
                    yield return f;
                foreach (var s in subs)
                {
                    try
                    {
                        if ((s.Attributes & FileAttributes.ReparsePoint) == 0)
                            stack.Push(s);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        /// <summary>删 root 里修改时间早于 cutoff 的文件，再删空文件夹（root 本身保留）。</summary>
        internal static void CleanFolder(string root, DateTime cutoff, DeepCleanResult result, CancellationToken token)
        {
            if (IsSafeRoot(root))
                DeleteFiles(root, cutoff, null, result, token);
        }

        /// <summary>
        /// 删 root 里修改时间早于 cutoff、名字符合 pattern 的文件，再删空文件夹（root 本身保留）。
        /// 调用前必须已经确认 root 是允许清理的位置。
        /// </summary>
        internal static void DeleteFiles(string root, DateTime cutoff, string pattern, DeepCleanResult result, CancellationToken token)
        {
            // 每个文件都按句柄确认实际在 root 里面才删；root 本身的路径经过联接就整个不删
            var trusted = SafeDelete.TrustedRoot(root);
            if (trusted == null)
            {
                if (Directory.Exists(root))
                    result.Errors.Add(root + "：路径经过联接或无法确认实际位置，已跳过");
                return;
            }
            foreach (var f in Walk(root, cutoff, pattern, token))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var size = f.Length;
                    if (!SafeDelete.Delete(f.FullName, trusted))
                    {
                        result.SkippedFiles++;
                        continue;
                    }
                    result.FreedBytes += size;
                    result.DeletedFiles++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                {
                    result.SkippedFiles++;
                }
            }
            RemoveEmptyFolders(new DirectoryInfo(root), cutoff, trusted, isRoot: true);
        }

        /// <summary>root 下修改时间早于 cutoff 的文件；不进入联接、符号链接。</summary>
        internal static IEnumerable<FileInfo> EligibleFiles(string root, DateTime cutoff, CancellationToken token) =>
            IsSafeRoot(root) ? Walk(root, cutoff, null, token) : Enumerable.Empty<FileInfo>();

        /// <summary>root 下修改时间早于 cutoff、名字符合 pattern（null 为全部）的文件；不检查 root 是否允许清理。</summary>
        internal static IEnumerable<FileInfo> Walk(string root, DateTime cutoff, string pattern, CancellationToken token)
        {
            if (!Directory.Exists(root) || OldVersions.IsReparse(root))
                yield break;
            var stack = new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(root));
            while (stack.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var dir = stack.Pop();
                FileInfo[] files;
                DirectoryInfo[] subs;
                try
                {
                    files = pattern == null ? dir.GetFiles() : dir.GetFiles(pattern);
                    subs = dir.GetDirectories();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                {
                    continue;
                }
                foreach (var f in files)
                {
                    DateTime written;
                    try
                    {
                        if ((f.Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;
                        written = f.LastWriteTime;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (written < cutoff)
                        yield return f;
                }
                foreach (var s in subs)
                {
                    try
                    {
                        if ((s.Attributes & FileAttributes.ReparsePoint) == 0 && !RuntimeCache.IsRuntimeFolder(s.Name))
                            stack.Push(s);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        private static bool RemoveEmptyFolders(DirectoryInfo dir, DateTime cutoff, string trustedRoot, bool isRoot)
        {
            DirectoryInfo[] subs;
            try
            {
                if (!isRoot && ((dir.Attributes & FileAttributes.ReparsePoint) != 0 || RuntimeCache.IsRuntimeFolder(dir.Name)))
                    return false;
                subs = dir.GetDirectories();
            }
            catch (Exception)
            {
                return false;
            }
            var allGone = true;
            foreach (var s in subs)
                allGone &= RemoveEmptyFolders(s, cutoff, trustedRoot, isRoot: false);
            if (isRoot || !allGone)
                return false;
            try
            {
                // 新建的空文件夹可能正要往里写东西，留着
                if (dir.CreationTime >= cutoff || dir.EnumerateFileSystemInfos().Any())
                    return false;
                return SafeDelete.Delete(dir.FullName, trustedRoot);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>只允许清理已知的几类文件夹，防止路径算错时删到别处。</summary>
        internal static bool IsSafeRoot(string root)
        {
            if (string.IsNullOrEmpty(root) || !Path.IsPathRooted(root))
                return false;
            string full;
            try
            {
                full = Path.GetFullPath(root).TrimEnd('\\');
            }
            catch (Exception)
            {
                return false;
            }
            if (full.Length <= 3 || !Directory.Exists(full))
                return false;
            try
            {
                if ((new DirectoryInfo(full).Attributes & FileAttributes.ReparsePoint) != 0)
                    return false;
            }
            catch (Exception)
            {
                return false;
            }
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
            return full.EndsWith(@"\AppData\Local\Temp", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(full, windows + @"\Temp", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(full, windows + @"\SoftwareDistribution\Download", StringComparison.OrdinalIgnoreCase)
                   || IsTestRoot(full);
        }

        /// <summary>单元测试用：系统临时目录下以 ycbox-deepclean-test 开头的文件夹。</summary>
        private static bool IsTestRoot(string full)
        {
            var name = Path.GetFileName(full);
            return name.StartsWith("ycbox-deepclean-test", StringComparison.OrdinalIgnoreCase)
                   && full.StartsWith(Path.GetTempPath().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        private static void WriteLog(string text)
        {
            try
            {
                var path = LogPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024)
                {
                    var old = File.ReadAllText(path, Encoding.UTF8);
                    File.WriteAllText(path, old.Substring(old.Length / 2), Encoding.UTF8);
                }
                File.AppendAllText(path, text, Encoding.UTF8);
            }
            catch (Exception)
            {
            }
        }
    }
}
