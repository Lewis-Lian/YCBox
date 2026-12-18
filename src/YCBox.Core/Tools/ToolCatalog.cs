using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using YCBox.Core.Uninstall;

namespace YCBox.Core.Tools
{
    public enum PackageKind
    {
        /// <summary>下载的就是 exe。</summary>
        Exe,

        /// <summary>zip，整个解压。</summary>
        Zip,

        /// <summary>Windows Installer 安装包，用“管理安装”（msiexec /a）只解出文件，不装进系统。</summary>
        Msi,
    }

    /// <summary>官网上的最新版。</summary>
    public sealed class ToolRelease
    {
        public string Version { get; internal set; }

        /// <summary>官方下载地址。</summary>
        public Uri Url { get; internal set; }

        /// <summary>
        /// 同一个文件在国内开源镜像站上的地址（山东大学、南京大学的 GitHub Release 镜像）。
        /// 镜像下载的文件和官方的一样要检查数字签名，签名对不上就当下载失败。
        /// </summary>
        public IReadOnlyList<Uri> Mirrors { get; internal set; } = new Uri[0];

        public PackageKind Kind { get; internal set; }

        /// <summary>按顺序尝试的下载地址：优先镜像时先镜像后官方，否则先官方后镜像。</summary>
        public IReadOnlyList<Uri> Sources(bool preferMirror)
        {
            var list = new List<Uri>();
            if (preferMirror)
                list.AddRange(Mirrors);
            list.Add(Url);
            if (!preferMirror)
                list.AddRange(Mirrors);
            return list;
        }
    }

    /// <summary>
    /// “常用工具”页里的一个第三方工具。YCBox 不附带它们：用户点“下载”后才从开发者的官网或官方 GitHub 下载，
    /// 放在 YCBox 程序文件夹的 Tools\名字 里（跟着程序走，拷到 U 盘也能用），以后直接打开。
    /// </summary>
    public sealed class ToolDefinition
    {
        public string Id { get; internal set; }
        public string Name { get; internal set; }
        public string Summary { get; internal set; }
        public string Publisher { get; internal set; }
        public string License { get; internal set; }
        public string Homepage { get; internal set; }

        /// <summary>大概的下载大小，给用户看的。</summary>
        public string SizeText { get; internal set; }

        internal string FolderName { get; set; }

        /// <summary>主程序在工具文件夹里的相对路径。</summary>
        internal string ExeName { get; set; }

        /// <summary>主程序数字签名的签名者（证书的 CN）。null 表示开发者没有签名（只有 HiBit Uninstaller）。</summary>
        public string Signer { get; internal set; }

        /// <summary>只从这些域名下载（含跳转后的地址）。</summary>
        internal string[] Hosts { get; set; }

        /// <summary>下载的文件不能比这个大。</summary>
        internal long MaxBytes { get; set; }

        /// <summary>本机能不能用；能用时为 null。</summary>
        public string UnsupportedReason { get; internal set; }

        internal Func<HttpClient, CancellationToken, Task<ToolRelease>> Resolve { get; set; }

        /// <summary>自带下载流程的工具（HiBit Uninstaller 沿用软件卸载页的下载代码）。</summary>
        internal Func<IProgress<int>, CancellationToken, Task<string>> CustomDownload { get; set; }

        /// <summary>解压到临时文件夹后、替换旧版前调用（比如给 Rufus 放 rufus.ini 让它便携运行）。</summary>
        internal Action<string> Prepare { get; set; }

        /// <summary>更新时把旧版里多出来的文件（工具自己的设置）搬到新版。整套软件（LibreOffice）不搬，免得新旧文件混在一起。</summary>
        internal bool KeepFilesOnUpdate { get; set; } = true;

        public bool IsSupported => UnsupportedReason == null;

        public string ToolDir => Path.Combine(ToolCatalog.Root, FolderName);

        public string ExePath => Path.Combine(ToolDir, ExeName);

        public bool IsDownloaded => InstalledApp.SafeExists(ExePath);

        /// <summary>已下载的版本号，不知道时为 null。</summary>
        public string DownloadedVersion => ToolCatalog.ReadVersion(ToolDir);

        /// <summary>查官网上的最新版。</summary>
        public async Task<ToolRelease> LatestAsync(CancellationToken token = default)
        {
            using (var client = ToolCatalog.CreateClient(true))
                return await Resolve(client, token).ConfigureAwait(false);
        }

        /// <summary>下载最新版（已下载时替换旧版，保留它自己的设置文件），返回版本号。progress 报告 0–100。</summary>
        public Task<string> DownloadAsync(IProgress<int> progress, CancellationToken token = default)
        {
            if (!IsSupported)
                throw new NotSupportedException(UnsupportedReason);
            return CustomDownload != null ? CustomDownload(progress, token) : ToolInstaller.InstallAsync(this, progress, token);
        }

        public Process Start()
        {
            return Process.Start(new ProcessStartInfo(ExePath)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(ExePath),
            });
        }

        /// <summary>删掉整个工具文件夹。</summary>
        public void Delete()
        {
            if (Directory.Exists(ToolDir))
                Directory.Delete(ToolDir, true);
        }
    }

    public static class ToolCatalog
    {
        /// <summary>程序文件夹里的 Tools。更新 YCBox 只覆盖程序自己的文件，不会动它。</summary>
        public static string Root { get; set; } = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tools");

        /// <summary>以前放在 %LocalAppData%\YCBox\Tools。</summary>
        private static string OldRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YCBox", "Tools");

        /// <summary>把旧位置下载过的工具搬到程序文件夹里（新位置已有的不动）。搬不动就留在原处，需要时重新下载。</summary>
        public static void MigrateOldDownloads()
        {
            try
            {
                if (!Directory.Exists(OldRoot) ||
                    string.Equals(Path.GetFullPath(OldRoot).TrimEnd('\\'), Path.GetFullPath(Root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return;
                Directory.CreateDirectory(Root);
                foreach (var dir in Directory.GetDirectories(OldRoot))
                {
                    var target = Path.Combine(Root, Path.GetFileName(dir));
                    if (Directory.Exists(target))
                        continue;
                    try
                    {
                        if (string.Equals(Path.GetPathRoot(dir), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase))
                            Directory.Move(dir, target);
                        else
                        {
                            CopyDir(dir, target);
                            Directory.Delete(dir, true);
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
                if (Directory.GetFileSystemEntries(OldRoot).Length == 0)
                    Directory.Delete(OldRoot);
            }
            catch (Exception)
            {
            }
        }

        private static void CopyDir(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source))
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
            foreach (var dir in Directory.GetDirectories(source))
                CopyDir(dir, Path.Combine(target, Path.GetFileName(dir)));
        }

        private static readonly string[] GitHubHosts =
        {
            "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com",
            SduMirrorHost, NjuMirrorHost,
        };

        /// <summary>GitHub 上的工具优先从国内镜像下载（设置里可以关）。App 启动时按设置赋值。</summary>
        public static bool PreferMirror { get; set; } = true;

        /// <summary>按页面上的顺序。</summary>
        public static IReadOnlyList<ToolDefinition> All { get; } = Create();

        private static ToolDefinition[] Create()
        {
            var os = Environment.OSVersion.Version;
            var arch = Arch;
            return new[]
            {
                new ToolDefinition
                {
                    Id = "everything", Name = "Everything",
                    Summary = "按文件名快速搜索全盘文件。",
                    Publisher = "voidtools", License = "免费软件", Homepage = "https://www.voidtools.com/zh-cn/",
                    SizeText = "约 2 MB",
                    FolderName = "Everything", ExeName = "everything.exe", Signer = "voidtools PTY LTD",
                    Hosts = new[] { "www.voidtools.com" }, MaxBytes = 32L << 20,
                    Resolve = ResolveEverythingAsync,
                },
                new ToolDefinition
                {
                    Id = "rufus", Name = "Rufus",
                    Summary = "制作系统启动 U 盘（会清空 U 盘）。",
                    Publisher = "Pete Batard / Akeo Consulting", License = "开源（GPL-3.0）", Homepage = "https://rufus.ie/zh/",
                    SizeText = "约 2 MB",
                    FolderName = "Rufus", ExeName = "rufus.exe", Signer = "Akeo Consulting",
                    Hosts = GitHubHosts, MaxBytes = 32L << 20,
                    Resolve = ResolveRufusAsync,
                    // 同目录有 rufus.ini 时 Rufus 把设置存在这里，不写注册表
                    Prepare = dir => { var ini = Path.Combine(dir, "rufus.ini"); if (!File.Exists(ini)) File.WriteAllText(ini, ""); },
                },
                new ToolDefinition
                {
                    Id = "officetoolplus", Name = "Office Tool Plus",
                    Summary = "安装、卸载和修复 Office。",
                    Publisher = "Yerong", License = "免费软件", Homepage = "https://otp.landian.vip/",
                    SizeText = "约 80 MB",
                    FolderName = "OfficeToolPlus", ExeName = "Office Tool Plus.exe", Signer = "Yerong Lai",
                    Hosts = GitHubHosts, MaxBytes = 300L << 20,
                    UnsupportedReason = os.Major < 10 || arch == "x86" ? "需要 64 位的 Windows 10 或更新版本" : null,
                    Resolve = ResolveOfficeToolAsync,
                },
                new ToolDefinition
                {
                    Id = "hibit", Name = "HiBit Uninstaller",
                    Summary = "卸载软件并清理残留，支持强制卸载。",
                    Publisher = "HiBitSoft", License = "免费软件", Homepage = HiBitTool.PageUrl,
                    SizeText = "约 6 MB",
                    FolderName = "HiBitUninstaller", ExeName = HiBitTool.ExeName, Signer = null,
                    Hosts = new[] { HiBitTool.Host }, MaxBytes = HiBitTool.MaxZipBytes,
                    Resolve = async (client, token) =>
                    {
                        var release = await HiBitTool.FetchReleaseAsync(client, token).ConfigureAwait(false);
                        return new ToolRelease { Version = release.Version, Url = release.ZipUrl, Kind = PackageKind.Zip };
                    },
                    CustomDownload = HiBitTool.DownloadAsync,
                },
                new ToolDefinition
                {
                    Id = LibreOfficeId, Name = "LibreOffice",
                    Summary = "免费办公软件。没装 Office 和 WPS 时，PDF 工具用它转换文档。",
                    Publisher = "The Document Foundation", License = "开源（MPL-2.0）", Homepage = "https://zh-cn.libreoffice.org/",
                    SizeText = "约 350 MB",
                    FolderName = "LibreOffice", ExeName = @"program\soffice.exe", Signer = "The Document Foundation",
                    Hosts = LibreOfficeHosts, MaxBytes = 600L << 20, KeepFilesOnUpdate = false,
                    Resolve = ResolveLibreOfficeAsync,
                },
            };
        }

        public const string LibreOfficeId = "libreoffice";

        /// <summary>LibreOffice（没装 Office 和 WPS 时转换文档用）。</summary>
        public static ToolDefinition LibreOffice => All.First(t => t.Id == LibreOfficeId);

        // ---- LibreOffice：国内开源镜像站（清华、中科大、南大）的 stable 目录，和官方同步 ----

        private const string LibreOfficeArchiveHost = "downloadarchive.documentfoundation.org";

        internal static readonly string[] LibreOfficeMirrors =
        {
            "https://mirrors.tuna.tsinghua.edu.cn/libreoffice/libreoffice/stable/",
            "https://mirrors.ustc.edu.cn/tdf/libreoffice/stable/",
            "https://mirrors.nju.edu.cn/tdf/libreoffice/stable/",
        };

        private static readonly string[] LibreOfficeHosts =
        {
            "mirrors.tuna.tsinghua.edu.cn", "mirrors.ustc.edu.cn", "mirrors.nju.edu.cn", LibreOfficeArchiveHost,
        };

        /// <summary>Win7/8 能用的最后一版（25.8 起要 Windows 10）。镜像站只留新版本，旧版从官方归档下载。</summary>
        internal const string LibreOfficeLegacyVersion = "25.2.7.2";

        private static async Task<ToolRelease> ResolveLibreOfficeAsync(HttpClient client, CancellationToken token)
        {
            var folder = Arch == "x86" ? "x86" : "x86_64";
            var suffix = Arch == "x86" ? "x86" : "x86-64";
            if (Environment.OSVersion.Version.Major < 10)
            {
                var v = LibreOfficeLegacyVersion;
                return new ToolRelease
                {
                    Version = v,
                    Kind = PackageKind.Msi,
                    Url = new Uri("https://" + LibreOfficeArchiveHost + "/libreoffice/old/" + v + "/win/" + folder + "/LibreOffice_" + v + "_Win_" + suffix + ".msi"),
                };
            }

            Exception error = null;
            foreach (var mirror in LibreOfficeMirrors)
            {
                try
                {
                    var html = await client.GetStringAsync(mirror).ConfigureAwait(false);
                    // 从新到旧找第一个有本机位数安装包的版本（32 位版以后可能不再提供）
                    foreach (var v in LibreOfficeVersions(html))
                    {
                        var dir = mirror + v + "/win/" + folder + "/";
                        var file = "LibreOffice_" + v + "_Win_" + suffix + ".msi";
                        string list;
                        try
                        {
                            list = await client.GetStringAsync(dir).ConfigureAwait(false);
                        }
                        catch (HttpRequestException)
                        {
                            continue;
                        }
                        if (list.IndexOf("\"" + file + "\"", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        return new ToolRelease
                        {
                            Version = v,
                            Kind = PackageKind.Msi,
                            Url = new Uri(dir + file),
                            Mirrors = LibreOfficeMirrors.Where(m => m != mirror).Select(m => new Uri(m + v + "/win/" + folder + "/" + file)).ToList(),
                        };
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    error = ex;
                }
            }
            throw new InvalidDataException("镜像站上找不到 LibreOffice 的安装包" + (error == null ? "。" : "：" + error.Message));
        }

        /// <summary>目录页里的版本文件夹（“26.8.3/”），从新到旧。</summary>
        internal static List<string> LibreOfficeVersions(string html)
        {
            var list = new List<Version>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html ?? "", @"href=""(\d+\.\d+\.\d+)/"""))
                if (Version.TryParse(m.Groups[1].Value, out var v) && !list.Contains(v))
                    list.Add(v);
            return list.OrderByDescending(v => v).Select(v => v.ToString()).ToList();
        }

        /// <summary>x86、x64 或 arm64。</summary>
        internal static string Arch =>
            !Environment.Is64BitOperatingSystem ? "x86"
            : RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64"
            : "x64";

        internal static HttpClient CreateClient(bool followRedirects)
        {
            // Win7 / .NET 4.8 默认可能不启用 TLS 1.2
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = followRedirects }) { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) YCBox");
            return client;
        }

        internal static string ReadVersion(string dir)
        {
            try
            {
                var file = Path.Combine(dir, "version.txt");
                return File.Exists(file) ? File.ReadAllText(file).Split('\n')[0].Trim() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>latest 比 current 新（版本号读不懂时，只要不一样就算新）。</summary>
        public static bool IsNewer(string latest, string current)
        {
            if (string.IsNullOrEmpty(latest))
                return false;
            if (string.IsNullOrEmpty(current))
                return true;
            if (Version.TryParse(latest, out var a) && Version.TryParse(current, out var b))
                return a > b;
            return !string.Equals(latest, current, StringComparison.OrdinalIgnoreCase);
        }

        // ---- Everything：读官网下载页 ----

        private const string EverythingPage = "https://www.voidtools.com/downloads/";

        private static readonly Regex EverythingLink = new Regex(
            @"href\s*=\s*[""'](?<path>[^""']*?Everything-(?<ver>\d+(?:\.\d+){2,3})\.(?<arch>x64|x86|ARM64)\.zip)[""']",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static async Task<ToolRelease> ResolveEverythingAsync(HttpClient client, CancellationToken token)
        {
            var page = new Uri(EverythingPage);
            string html;
            using (var response = await client.GetAsync(page, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                ToolInstaller.EnsureHost(response, "www.voidtools.com");
                html = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
            return ParseEverything(html, page, Arch)
                   ?? throw new InvalidDataException("官网上找不到下载链接。");
        }

        /// <summary>从下载页里找便携版 zip。ARM64 的电脑没有对应版本时用 x64 版。只接受官网的 HTTPS 地址。</summary>
        internal static ToolRelease ParseEverything(string html, Uri page, string arch)
        {
            if (string.IsNullOrEmpty(html))
                return null;
            ToolRelease fallback = null;
            foreach (Match match in EverythingLink.Matches(html))
            {
                if (!Uri.TryCreate(page, WebUtility.HtmlDecode(match.Groups["path"].Value), out var url) ||
                    url.Scheme != Uri.UriSchemeHttps || !string.Equals(url.Host, page.Host, StringComparison.OrdinalIgnoreCase))
                    continue;
                var release = new ToolRelease { Version = match.Groups["ver"].Value, Url = url, Kind = PackageKind.Zip };
                var linkArch = match.Groups["arch"].Value;
                if (string.Equals(linkArch, arch, StringComparison.OrdinalIgnoreCase))
                    return release;
                if (arch == "arm64" && fallback == null && string.Equals(linkArch, "x64", StringComparison.OrdinalIgnoreCase))
                    fallback = release;
            }
            return fallback;
        }

        // ---- GitHub：releases/latest 会跳到 releases/tag/版本号，不用 API（不受每小时 60 次限制） ----

        private static readonly Regex SafeTag = new Regex(@"^v?\d+(?:\.\d+){1,3}$", RegexOptions.CultureInvariant);

        internal static async Task<string> LatestTagAsync(string repo, CancellationToken token)
        {
            using (var client = CreateClient(false))
            using (var response = await client.GetAsync("https://github.com/" + repo + "/releases/latest", HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                var code = (int)response.StatusCode;
                if (code < 300 || code > 399 || response.Headers.Location == null)
                    throw new InvalidDataException("GitHub 没有返回最新版本（HTTP " + code + "）。");
                return ParseLatestTag(response.Headers.Location, repo)
                       ?? throw new InvalidDataException("读不懂 GitHub 返回的最新版本地址：" + response.Headers.Location);
            }
        }

        /// <summary>从 https://github.com/仓库/releases/tag/v1.2.3 里取出 v1.2.3。</summary>
        internal static string ParseLatestTag(Uri location, string repo)
        {
            if (location == null)
                return null;
            if (!location.IsAbsoluteUri)
                location = new Uri(new Uri("https://github.com/"), location);
            if (location.Scheme != Uri.UriSchemeHttps || !string.Equals(location.Host, "github.com", StringComparison.OrdinalIgnoreCase))
                return null;
            var prefix = "/" + repo + "/releases/tag/";
            var path = location.AbsolutePath;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return null;
            var tag = Uri.UnescapeDataString(path.Substring(prefix.Length));
            return SafeTag.IsMatch(tag) ? tag : null;
        }

        // ---- Rufus：4.x 只支持 Windows 8 及以上，Win7 用最后一个支持它的 3.22 ----

        private const string RufusRepo = "pbatard/rufus";

        private static async Task<ToolRelease> ResolveRufusAsync(HttpClient client, CancellationToken token)
        {
            if (Environment.OSVersion.Version < new Version(6, 2))
                return RufusRelease("v3.22", "x86");
            return RufusRelease(await LatestGitHubTagAsync(client, RufusRepo, token).ConfigureAwait(false), Arch);
        }

        internal static ToolRelease RufusRelease(string tag, string arch)
        {
            var version = tag.TrimStart('v');
            string file;
            if (version.StartsWith("3.", StringComparison.Ordinal))
                file = "rufus-" + version + "p.exe";               // 3.x 只有 32 位版，64 位系统也能用
            else if (arch == "arm64")
                file = "rufus-" + version + "_arm64.exe";
            else if (arch == "x86")
                file = "rufus-" + version + "_x86.exe";
            else
                file = "rufus-" + version + "p.exe";
            return new ToolRelease
            {
                Version = version,
                Url = new Uri("https://github.com/" + RufusRepo + "/releases/download/" + tag + "/" + file),
                // 镜像站只留最新版，Win7 用的 3.22 只有官方有
                Mirrors = version.StartsWith("3.", StringComparison.Ordinal) ? new Uri[0] : MirrorUrls(RufusRepo, tag, file),
                Kind = PackageKind.Exe,
            };
        }

        // ---- Office Tool Plus：带 .NET 运行库的版本，不用另装运行库 ----

        private const string OfficeToolRepo = "YerongAI/Office-Tool";

        private static async Task<ToolRelease> ResolveOfficeToolAsync(HttpClient client, CancellationToken token) =>
            OfficeToolRelease(await LatestGitHubTagAsync(client, OfficeToolRepo, token).ConfigureAwait(false), Arch);

        internal static ToolRelease OfficeToolRelease(string tag, string arch)
        {
            if (!tag.StartsWith("v", StringComparison.Ordinal))
                tag = "v" + tag;
            var file = "Office_Tool_with_runtime_" + tag + "_" + (arch == "arm64" ? "arm64" : "x64") + ".zip";
            return new ToolRelease
            {
                Version = tag.Substring(1),
                Url = new Uri("https://github.com/" + OfficeToolRepo + "/releases/download/" + tag + "/" + file),
                Mirrors = MirrorUrls(OfficeToolRepo, tag, file),
                Kind = PackageKind.Zip,
            };
        }

        // ---- 国内镜像：山东大学、南京大学开源镜像站同步了 Rufus 和 Office Tool Plus 的 GitHub Release ----

        internal const string SduMirrorHost = "mirrors.sdu.edu.cn";
        internal const string NjuMirrorHost = "mirror.nju.edu.cn";

        /// <summary>
        /// 山东大学：github-release/作者_仓库/tag/文件；南京大学：github-release/作者/仓库/LatestRelease/文件（只有最新版）。
        /// 文件名里带版本号，镜像还没同步到这个版本时就是 404，自动换下一个地址。
        /// </summary>
        internal static Uri[] MirrorUrls(string repo, string tag, string file) => new[]
        {
            new Uri("https://" + SduMirrorHost + "/github-release/" + repo.Replace('/', '_') + "/" + tag + "/" + file),
            new Uri("https://" + NjuMirrorHost + "/github-release/" + repo + "/LatestRelease/" + file),
        };

        /// <summary>查最新版本号：按设置先问 GitHub 或先看山东大学镜像的目录，一个不通换另一个。</summary>
        internal static async Task<string> LatestGitHubTagAsync(HttpClient client, string repo, CancellationToken token)
        {
            var order = PreferMirror
                ? new Func<Task<string>>[] { () => MirrorLatestTagAsync(client, repo, token), () => LatestTagAsync(repo, token) }
                : new Func<Task<string>>[] { () => LatestTagAsync(repo, token), () => MirrorLatestTagAsync(client, repo, token) };
            Exception first = null;
            foreach (var step in order)
            {
                try
                {
                    return await step().ConfigureAwait(false);
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    first = first ?? ex;
                }
            }
            throw first;
        }

        private static async Task<string> MirrorLatestTagAsync(HttpClient client, string repo, CancellationToken token)
        {
            var page = new Uri("https://" + SduMirrorHost + "/github-release/" + repo.Replace('/', '_') + "/");
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                cts.CancelAfter(TimeSpan.FromSeconds(20));
                using (var response = await client.GetAsync(page, cts.Token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    ToolInstaller.EnsureHost(response, SduMirrorHost);
                    var html = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return ParseMirrorTags(html) ?? throw new InvalidDataException("镜像站上没找到版本目录。");
                }
            }
        }

        private static readonly Regex MirrorTagLink = new Regex(@"href\s*=\s*[""'](?:\./)?(?<tag>v?\d+(?:\.\d+){1,3})/[""']", RegexOptions.CultureInvariant);

        /// <summary>从镜像站的目录页里取出版本号最大的那个文件夹名（比如 v4.16）。</summary>
        internal static string ParseMirrorTags(string html)
        {
            if (string.IsNullOrEmpty(html))
                return null;
            string best = null;
            Version bestVersion = null;
            foreach (Match match in MirrorTagLink.Matches(html))
            {
                var tag = match.Groups["tag"].Value;
                if (!Version.TryParse(tag.TrimStart('v'), out var version))
                    continue;
                if (bestVersion == null || version > bestVersion)
                {
                    best = tag;
                    bestVersion = version;
                }
            }
            return best;
        }
    }
}
