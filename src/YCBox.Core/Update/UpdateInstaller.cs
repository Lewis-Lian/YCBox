using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using YCBox.Core.Uninstall;

namespace YCBox.Core.Update
{
    /// <summary>
    /// 下载并安装新版本（便携版：整个程序目录就是一份 zip）。
    ///
    /// 1. 旧版下载 YCBox-版本号.zip 到 程序目录\_update\版本号\，用 GitHub 给的 SHA-256 校验，解压到 payload\。
    ///    暂存目录放在程序目录里：权限和程序本身一样（装在 Program Files 时只有管理员能写），而且和程序在同一个盘。
    /// 2. 旧版用 payload 里的【新版】YCBox.exe 启动 --apply-update，然后自己退出。
    /// 3. 新版等旧进程退出，把 payload 里的文件逐个覆盖到程序目录（被覆盖的旧文件先挪到 backup\，
    ///    中途出错就全部挪回去），再打开程序目录里的新版 YCBox.exe。
    /// 4. 新版正常启动后删掉 _update。
    /// 程序目录里 payload 没有的文件（比如旧版用过、新版不要了的）保持不动；Data、Tools 永远不覆盖。
    /// 安装版（Inno Setup）也走这套流程，YCBox 启动时再把“应用和功能”里的版本号改成新版（见 InstallRegistration）。
    /// </summary>
    public static class UpdateInstaller
    {
        public const string ExeName = "YCBox.exe";
        public const string StagingFolder = "_update";
        public const string ApplyArg = "--apply-update";

        /// <summary>压缩包上限（正常只有几 MB），解压后上限和文件数上限：只用来挡住损坏或恶意的压缩包。</summary>
        internal const long MaxPackageBytes = 200L * 1024 * 1024;
        internal const long MaxExtractedBytes = 1024L * 1024 * 1024;
        internal const int MaxEntries = 20000;

        /// <summary>文件被占用时重试的次数（每次隔 0.5 秒）；测试里会调小。</summary>
        internal static int RetryAttempts = 20;

        public static string AppDir => AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');

        public static string StagingRoot(string appDir) => Path.Combine(appDir, StagingFolder);

        public static string LogPath => AppPaths.Data("update.log");

        /// <summary>下载、校验、解压，返回解压出的程序目录（里面有新版 YCBox.exe）。progress 报告 0–100。</summary>
        public static async Task<string> DownloadAsync(ReleaseInfo release, string appDir, IProgress<int> progress, CancellationToken token = default)
        {
            using (var stall = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                try
                {
                    return await DownloadAsync(release, appDir, progress, stall, Tools.ToolInstaller.StallTimeout).ConfigureAwait(false);
                }
                catch (Exception) when (stall.IsCancellationRequested)
                {
                    // 停止时响应被直接关掉，抛出来的可能是别的异常，统一成这两种
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException("下载长时间没有进展，请检查网络后重试。");
                }
            }
        }

        private static async Task<string> DownloadAsync(ReleaseInfo release, string appDir, IProgress<int> progress, CancellationTokenSource stall, TimeSpan stallTimeout)
        {
            var token = stall.Token;
            var package = release?.Package ?? throw new InvalidDataException("该版本不支持自动安装，请到发布页下载。");
            if (package.Size > MaxPackageBytes)
                throw new InvalidDataException("更新包大小不对，已停止。");

            var dir = Path.Combine(StagingRoot(appDir), UpdateChecker.Format(release.Version));
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            var zip = Path.Combine(dir, package.Name);

            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            {
                stall.CancelAfter(stallTimeout);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("YCBox-Updater");
                using (var response = await client.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                using (token.Register(response.Dispose))
                {
                    response.EnsureSuccessStatusCode();
                    // GitHub 会转到它自己的下载服务器；文件对不对最后靠 SHA-256 判断，这里只要求仍是 HTTPS
                    if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
                        throw new InvalidDataException("下载地址被转到了不安全的连接，已停止。");
                    var total = response.Content.Headers.ContentLength ?? package.Size;
                    if (total > MaxPackageBytes)
                        throw new InvalidDataException("更新包大小不对，已停止。");
                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = File.Create(zip))
                        await CopyAsync(input, output, total, progress, stall, stallTimeout).ConfigureAwait(false);
                }
                // 下完了：校验和解压不算“没有进展”
                stall.CancelAfter(Timeout.InfiniteTimeSpan);
            }
            token.ThrowIfCancellationRequested();

            if (!string.Equals(Sha256(zip), package.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteDir(dir);
                throw new InvalidDataException("更新包校验失败，已删除，请重试。");
            }

            try
            {
                var root = Extract(zip, Path.Combine(dir, "payload"));
                progress?.Report(100);
                return root;
            }
            catch
            {
                TryDeleteDir(dir);
                throw;
            }
        }

        /// <summary>
        /// 边下边存。每收到一段数据就重新计时，超过 stallTimeout 没有数据，stall 会取消，读取随之中断
        /// （.NET Framework 读响应流时不一定理会取消，所以同时把流关掉）。
        /// </summary>
        internal static async Task CopyAsync(Stream input, Stream output, long total, IProgress<int> progress, CancellationTokenSource stall, TimeSpan stallTimeout)
        {
            var token = stall.Token;
            using (token.Register(input.Dispose))
            {
                var buffer = new byte[81920];
                long done = 0;
                int read;
                var last = -1;
                while ((read = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                {
                    stall.CancelAfter(stallTimeout);
                    done += read;
                    if (done > MaxPackageBytes)
                        throw new InvalidDataException("更新包大小不对，已停止。");
                    await output.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                    var percent = total > 0 ? (int)Math.Min(99, done * 100 / total) : last;
                    if (percent != last)
                        progress?.Report(last = percent);
                }
                token.ThrowIfCancellationRequested();
            }
        }

        /// <summary>
        /// 解压到 payloadDir，返回包含 YCBox.exe 的目录（zip 里可以直接是程序文件，也可以套一层文件夹）。
        /// 不接受写到 payloadDir 外面的条目（zip slip）。
        /// </summary>
        internal static string Extract(string zipPath, string payloadDir)
        {
            var root = Path.GetFullPath(payloadDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            Directory.CreateDirectory(root);
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                if (archive.Entries.Count > MaxEntries)
                    throw new InvalidDataException("更新包里的文件太多，已停止。");
                long total = 0;
                foreach (var entry in archive.Entries)
                {
                    total += entry.Length;
                    if (total > MaxExtractedBytes)
                        throw new InvalidDataException("更新包解压后太大，已停止。");
                    var target = Path.GetFullPath(Path.Combine(root, entry.FullName));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("更新包里有不合法的路径（" + entry.FullName + "），已停止。");
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }

            var app = FindAppRoot(root.TrimEnd(Path.DirectorySeparatorChar))
                      ?? throw new InvalidDataException("更新包里没有 " + ExeName + "，已停止。");
            if (!HiBitTool.LooksLikeWindowsProgram(Path.Combine(app, ExeName)))
                throw new InvalidDataException("更新包里的 " + ExeName + " 不是有效的 Windows 程序，已停止。");
            return app;
        }

        private static string FindAppRoot(string dir)
        {
            if (File.Exists(Path.Combine(dir, ExeName)))
                return dir;
            var subs = Directory.GetDirectories(dir);
            if (subs.Length == 1 && Directory.GetFiles(dir).Length == 0 && File.Exists(Path.Combine(subs[0], ExeName)))
                return subs[0];
            return null;
        }

        /// <summary>用新版启动覆盖程序：它等本进程退出后开始覆盖。调用方随后必须立刻退出。</summary>
        public static void StartApply(string payloadRoot, string appDir)
        {
            var exe = Path.Combine(payloadRoot, ExeName);
            Process.Start(new ProcessStartInfo(exe)
            {
                Arguments = ApplyArg + " " + Process.GetCurrentProcess().Id + " \"" + appDir.TrimEnd('\\', '/') + "\"",
                WorkingDirectory = payloadRoot,
                UseShellExecute = true,
            });
        }

        /// <summary>
        /// 新版里运行（YCBox.exe --apply-update 进程号 程序目录）：等旧进程退出，覆盖，再打开新版。
        /// 返回 null 表示成功；否则返回给用户看的错误（这时旧文件已还原，并已重新打开旧版）。
        /// </summary>
        public static string RunApply(string[] args, string payloadRoot)
        {
            try
            {
                if (args.Length < 3 || !int.TryParse(args[1], out var pid))
                    return "更新参数不对。";
                var target = Path.GetFullPath(args[2]).TrimEnd('\\', '/');
                payloadRoot = Path.GetFullPath(payloadRoot).TrimEnd('\\', '/');

                // 只从 程序目录\_update\ 里运行，只覆盖确实装着 YCBox 的目录
                if (!File.Exists(Path.Combine(target, ExeName)))
                    return "要更新的目录里没有 " + ExeName + "：" + target;
                var staging = StagingRoot(target) + Path.DirectorySeparatorChar;
                if (!payloadRoot.StartsWith(staging, StringComparison.OrdinalIgnoreCase))
                    return "更新程序不在 " + StagingFolder + " 目录里，已停止。";

                Log("开始更新 " + target + "，来源 " + payloadRoot);
                WaitForExit(pid, TimeSpan.FromSeconds(60));
                var backup = Path.Combine(Path.GetDirectoryName(payloadRoot), "backup");
                try
                {
                    var count = Apply(payloadRoot, target, backup);
                    Log("已覆盖 " + count + " 个文件");
                }
                catch (Exception ex)
                {
                    Log("更新失败，已还原：" + ex);
                    TryStart(target);
                    return "更新没有完成，已恢复到原来的版本。\n" + ex.Message;
                }
                TryStart(target);
                return null;
            }
            catch (Exception ex)
            {
                Log("更新出错：" + ex);
                return ex.Message;
            }
        }

        private static void WaitForExit(int pid, TimeSpan timeout)
        {
            try
            {
                using (var process = Process.GetProcessById(pid))
                    process.WaitForExit((int)timeout.TotalMilliseconds);
            }
            catch (ArgumentException)
            {
                // 已经退出了
            }
        }

        /// <summary>
        /// 把 payloadRoot 里的文件覆盖到 targetDir。被覆盖的文件先挪到 backupDir；
        /// 任何一个文件失败，就删掉已经复制的新文件、把旧文件挪回去，再抛出异常。返回覆盖的文件数。
        /// </summary>
        internal static int Apply(string payloadRoot, string targetDir, string backupDir)
        {
            var source = Path.GetFullPath(payloadRoot).TrimEnd('\\', '/');
            var target = Path.GetFullPath(targetDir).TrimEnd('\\', '/');
            if (Directory.Exists(backupDir))
                Directory.Delete(backupDir, true);

            var done = new List<(string Dest, string Backup)>();
            try
            {
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).ToList())
                {
                    var rel = file.Substring(source.Length + 1);
                    if (IsUserFolder(rel))
                        continue;
                    var dest = Path.Combine(target, rel);
                    string saved = null;
                    if (File.Exists(dest))
                    {
                        saved = Path.Combine(backupDir, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(saved));
                        // 运行中的 exe/dll 不能覆盖，但可以改名挪走
                        Retry(() => File.Move(dest, saved));
                    }
                    done.Add((dest, saved));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    Retry(() => File.Copy(file, dest, false));
                }
                return done.Count;
            }
            catch
            {
                for (var i = done.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (File.Exists(done[i].Dest) && (done[i].Backup == null || File.Exists(done[i].Backup)))
                            File.Delete(done[i].Dest);
                        if (done[i].Backup != null && File.Exists(done[i].Backup))
                            File.Move(done[i].Backup, done[i].Dest);
                    }
                    catch (Exception)
                    {
                        // 尽量还原，剩下的留在 backup 里
                    }
                }
                throw;
            }
        }

        /// <summary>
        /// 程序文件夹里属于用户的文件夹：数据（Data）、下载的工具（Tools）、更新暂存（_update）。
        /// 更新包里万一带了它们也不覆盖，免得冲掉用户的设置和备份。
        /// </summary>
        internal static bool IsUserFolder(string relativePath)
        {
            var top = relativePath.Split('\\', '/')[0];
            return string.Equals(top, AppPaths.DataFolderName, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(top, "Tools", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(top, StagingFolder, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>杀毒软件扫描等会短暂占用文件，等一会儿再试。</summary>
        private static void Retry(Action action)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    action();
                    return;
                }
                catch (IOException) when (attempt < RetryAttempts)
                {
                    Thread.Sleep(500);
                }
                catch (UnauthorizedAccessException) when (attempt < RetryAttempts)
                {
                    Thread.Sleep(500);
                }
            }
        }

        private static void TryStart(string target)
        {
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(target, ExeName))
                {
                    WorkingDirectory = target,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                Log("重新打开失败：" + ex.Message);
            }
        }

        /// <summary>正常启动后删掉上次更新留下的暂存目录（删不掉就下次再删）。</summary>
        public static void CleanupStaging(string appDir)
        {
            TryDeleteDir(StagingRoot(appDir));
        }

        private static void TryDeleteDir(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
            catch (Exception)
            {
            }
        }

        private static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        private static void Log(string line)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + Environment.NewLine);
            }
            catch (Exception)
            {
            }
        }
    }
}
