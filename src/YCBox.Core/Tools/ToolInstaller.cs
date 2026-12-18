using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using YCBox.Core.Uninstall;

namespace YCBox.Core.Tools
{
    /// <summary>
    /// 下载 → 解压到临时文件夹 → 检查主程序的数字签名 → 替换旧版。
    /// 任何一步不对都不动已下载的旧版。
    /// </summary>
    internal static class ToolInstaller
    {
        /// <summary>zip 里最多这么多个文件、解压后最多这么大。</summary>
        internal const int MaxEntries = 5000;
        internal const long MaxExtractedBytes = 1L << 30;

        public static async Task<string> InstallAsync(ToolDefinition tool, IProgress<int> progress, CancellationToken token)
        {
            Directory.CreateDirectory(ToolCatalog.Root);
            var staging = tool.ToolDir + ".new";
            var package = tool.ToolDir + ".download";
            DeleteDir(staging);
            TryDelete(package);

            ToolRelease release;
            try
            {
                using (var client = ToolCatalog.CreateClient(true))
                {
                    release = await tool.Resolve(client, token).ConfigureAwait(false);
                    var sources = release?.Url == null ? new Uri[0] : release.Sources(ToolCatalog.PreferMirror);
                    foreach (var url in sources)
                    {
                        if (url.Scheme != Uri.UriSchemeHttps || !IsAllowed(url, tool.Hosts))
                            throw new InvalidDataException("找到的下载地址不是 " + tool.Name + " 的官方地址（" + url + "），已停止下载。");
                    }
                    if (sources.Count == 0)
                        throw new InvalidDataException("没找到 " + tool.Name + " 的下载地址。");

                    // 一个地址不通（连不上、404、卡住不动、签名不对）就换下一个；都不行时报官方地址的错误
                    Exception first = null, official = null;
                    var done = false;
                    foreach (var url in sources)
                    {
                        try
                        {
                            DeleteDir(staging);
                            TryDelete(package);
                            progress?.Report(0);
                            await DownloadFileAsync(client, url, package, tool, progress, token).ConfigureAwait(false);
                            Unpack(tool, release, url, package, staging);
                            done = true;
                            break;
                        }
                        catch (Exception ex) when (!token.IsCancellationRequested)
                        {
                            first = first ?? ex;
                            if (url == release.Url)
                                official = ex;
                        }
                    }
                    if (!done)
                        throw official ?? first;
                }

                Replace(tool, staging);
            }
            finally
            {
                TryDelete(package);
                DeleteDir(staging);
            }
            progress?.Report(100);
            return release.Version;
        }

        /// <summary>解压（或复制 exe）到 staging，检查主程序和签名，写 version.txt。</summary>
        private static void Unpack(ToolDefinition tool, ToolRelease release, Uri url, string package, string staging)
        {
            Directory.CreateDirectory(staging);
            if (release.Kind == PackageKind.Zip)
                ExtractZip(package, staging);
            else if (release.Kind == PackageKind.Msi)
            {
                // 先查安装包本身的签名，再让 msiexec 解包
                var msi = package + ".msi";
                TryDelete(msi);
                File.Move(package, msi);
                try
                {
                    if (tool.Signer != null)
                    {
                        var bad = Authenticode.Check(msi, tool.Signer);
                        if (bad != null)
                            throw new InvalidDataException("下载的 " + tool.Name + " 安装包" + bad + "，可能被篡改，已停止。");
                    }
                    ExtractMsi(msi, staging);
                }
                finally
                {
                    TryDelete(msi);
                }
                HoistProgram(staging, tool.ExeName);
            }
            else
                File.Copy(package, Path.Combine(staging, tool.ExeName));
            TryDelete(package);

            var exe = Path.Combine(staging, tool.ExeName);
            if (!File.Exists(exe))
                throw new InvalidDataException("下载的文件里没有 " + tool.ExeName + "，可能是官网改版了。");
            if (!HiBitTool.LooksLikeWindowsProgram(exe))
                throw new InvalidDataException("下载的 " + tool.ExeName + " 不是有效的 Windows 程序，已停止。");
            if (tool.Signer != null)
            {
                var problem = Authenticode.Check(exe, tool.Signer);
                if (problem != null)
                    throw new InvalidDataException("下载的 " + tool.Name + " " + problem + "，可能被篡改，已停止。");
            }
            tool.Prepare?.Invoke(staging);
            File.WriteAllText(Path.Combine(staging, "version.txt"), release.Version + "\n" + url + "\n");
        }

        /// <summary>这么久一个字节都没收到，就当这个地址卡住了，换下一个。</summary>
        internal static TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

        internal static bool IsAllowed(Uri url, string[] hosts) =>
            url != null && hosts.Any(h => string.Equals(url.Host, h, StringComparison.OrdinalIgnoreCase));

        internal static void EnsureHost(HttpResponseMessage response, params string[] hosts)
        {
            var final = response.RequestMessage?.RequestUri;
            if (final == null || final.Scheme != Uri.UriSchemeHttps || !IsAllowed(final, hosts))
                throw new InvalidDataException("下载地址被转到了官方以外的地方（" + final + "），已停止下载。");
        }

        private static async Task DownloadFileAsync(HttpClient client, Uri url, string path, ToolDefinition tool, IProgress<int> progress, CancellationToken outer)
        {
            using (var stall = CancellationTokenSource.CreateLinkedTokenSource(outer))
            {
                try
                {
                    await DownloadFileAsync(client, url, path, tool, progress, stall).ConfigureAwait(false);
                }
                catch (Exception) when (stall.IsCancellationRequested && !outer.IsCancellationRequested)
                {
                    // 卡住被取消（或响应被关掉）
                    throw new TimeoutException(url.Host + " 长时间没有响应。");
                }
            }
        }

        private static async Task DownloadFileAsync(HttpClient client, Uri url, string path, ToolDefinition tool, IProgress<int> progress, CancellationTokenSource stall)
        {
            var token = stall.Token;
            stall.CancelAfter(StallTimeout);
            using (var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            // .NET Framework 读响应流时不一定理会取消，卡住时直接关掉响应
            using (token.Register(response.Dispose))
            {
                response.EnsureSuccessStatusCode();
                EnsureHost(response, tool.Hosts);
                var total = response.Content.Headers.ContentLength ?? 0;
                if (total > tool.MaxBytes)
                    throw new InvalidDataException("下载的文件太大，不像是 " + tool.Name + "。");
                using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var output = File.Create(path))
                {
                    var buffer = new byte[81920];
                    long done = 0;
                    int read;
                    var last = -1;
                    while ((read = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                    {
                        stall.CancelAfter(StallTimeout);
                        done += read;
                        if (done > tool.MaxBytes)
                            throw new InvalidDataException("下载的文件太大，不像是 " + tool.Name + "。");
                        await output.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                        if (total > 0)
                        {
                            // 留 1% 给解压和检查签名
                            var percent = (int)(done * 99 / total);
                            if (percent != last)
                                progress?.Report(last = percent);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 解压整个 zip。不接受跳出目标文件夹的路径；zip 里只有一个顶层文件夹时把它的内容提上来
        /// （Office Tool Plus 的 zip 里是“Office Tool\…”）。
        /// </summary>
        internal static void ExtractZip(string zipPath, string targetDir)
        {
            var root = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                if (archive.Entries.Count > MaxEntries)
                    throw new InvalidDataException("压缩包里的文件太多，已停止。");
                if (archive.Entries.Sum(e => e.Length) > MaxExtractedBytes)
                    throw new InvalidDataException("压缩包解压后太大，已停止。");

                var prefix = CommonTopFolder(archive.Entries.Select(e => e.FullName));
                foreach (var entry in archive.Entries)
                {
                    var name = entry.FullName.Replace('\\', '/');
                    if (prefix != null)
                        name = name.Substring(prefix.Length);
                    if (name.Length == 0 || name.EndsWith("/", StringComparison.Ordinal))
                        continue;
                    var target = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("压缩包里有不安全的路径（" + entry.FullName + "），已停止。");
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }
        }

        /// <summary>msiexec 解包最多等多久。</summary>
        internal static TimeSpan MsiTimeout = TimeSpan.FromMinutes(15);

        /// <summary>“管理安装”：把安装包里的文件解到 targetDir，不写注册表、不进“程序和功能”。</summary>
        internal static void ExtractMsi(string msiPath, string targetDir)
        {
            var log = Path.Combine(Path.GetTempPath(), "YCBox-msi-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".log");
            var info = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                "/a \"" + msiPath + "\" /qn TARGETDIR=\"" + targetDir.TrimEnd('\\') + "\" /l*v \"" + log + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            try
            {
                using (var p = System.Diagnostics.Process.Start(info))
                {
                    if (!p.WaitForExit((int)MsiTimeout.TotalMilliseconds))
                    {
                        try
                        {
                            p.Kill();
                        }
                        catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                        {
                        }
                        throw new TimeoutException("解压安装包超时。");
                    }
                    // 0 成功，3010 要重启（管理安装不会出现，但也算成功）
                    if (p.ExitCode != 0 && p.ExitCode != 3010)
                        throw new InvalidDataException("解压安装包失败（msiexec 返回 " + p.ExitCode + "）。");
                }
            }
            finally
            {
                TryDelete(log);
            }
        }

        /// <summary>
        /// 管理安装会按安装包里的目录结构摆放（可能多套一两层文件夹）。找到主程序，把它所在的软件根目录提到 staging 下，
        /// 再删掉解包时留下的 .msi 副本。
        /// </summary>
        internal static void HoistProgram(string staging, string exeName)
        {
            var wanted = Path.Combine(staging, exeName);
            if (File.Exists(wanted))
            {
                foreach (var msi in Directory.GetFiles(staging, "*.msi"))
                    TryDelete(msi);
                return;
            }
            var found = Directory.EnumerateFiles(staging, Path.GetFileName(exeName), SearchOption.AllDirectories)
                .FirstOrDefault(f => f.EndsWith(Path.DirectorySeparatorChar + exeName, StringComparison.OrdinalIgnoreCase));
            if (found == null)
                return;
            var root = found.Substring(0, found.Length - exeName.Length).TrimEnd(Path.DirectorySeparatorChar);
            var moved = staging + ".root";
            DeleteDir(moved);
            Directory.Move(root, moved);
            DeleteDir(staging);
            Directory.Move(moved, staging);
            foreach (var msi in Directory.GetFiles(staging, "*.msi"))
                TryDelete(msi);
        }

        /// <summary>所有条目都在同一个顶层文件夹里时返回“文件夹名/”，否则 null。</summary>
        internal static string CommonTopFolder(System.Collections.Generic.IEnumerable<string> names)
        {
            string top = null;
            foreach (var raw in names)
            {
                var name = raw.Replace('\\', '/');
                var slash = name.IndexOf('/');
                if (slash <= 0)
                    return null;
                var first = name.Substring(0, slash + 1);
                if (top == null)
                    top = first;
                else if (!string.Equals(top, first, StringComparison.Ordinal))
                    return null;
            }
            return top;
        }

        /// <summary>
        /// 用新版替换旧版。旧版里有、新版里没有的文件（工具自己的设置、索引）搬到新版里。
        /// 工具正在运行时文件夹改不了名，直接报错，旧版不受影响。
        /// </summary>
        private static void Replace(ToolDefinition tool, string staging)
        {
            var dir = tool.ToolDir;
            var old = dir + ".old";
            DeleteDir(old);
            if (Directory.Exists(dir))
            {
                try
                {
                    Directory.Move(dir, old);
                }
                catch (IOException)
                {
                    throw new IOException(tool.Name + " 可能正在运行，先关掉它再更新。");
                }
                catch (UnauthorizedAccessException)
                {
                    throw new IOException(tool.Name + " 可能正在运行，先关掉它再更新。");
                }
                if (tool.KeepFilesOnUpdate)
                    KeepUserFiles(old, staging);
            }
            try
            {
                Directory.Move(staging, dir);
            }
            catch (Exception)
            {
                if (Directory.Exists(old) && !Directory.Exists(dir))
                    Directory.Move(old, dir);
                throw;
            }
            DeleteDir(old);
        }

        internal static void KeepUserFiles(string oldDir, string newDir)
        {
            var root = Path.GetFullPath(oldDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var file in Directory.EnumerateFiles(oldDir, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetFullPath(file).Substring(root.Length);
                if (string.Equals(relative, "version.txt", StringComparison.OrdinalIgnoreCase))
                    continue;
                var target = Path.Combine(newDir, relative);
                if (File.Exists(target))
                    continue;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(file, target);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        private static void DeleteDir(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
