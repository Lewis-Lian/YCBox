using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace YCBox.Core.Uninstall
{
    /// <summary>
    /// Windows 预装应用（商店应用，AppX 包）：用系统自带的 PowerShell 读取和卸载，只对当前用户。
    /// Win10 起才列出来（Win7 没有商店应用，Win8 的 PowerShell 缺少区分系统组件的属性）。
    /// 框架包、资源包、系统签名的组件和系统标为“不可移除”的包不列出来，卸载了会出问题。
    /// </summary>
    public static class StoreApps
    {
        public static bool Supported => Environment.OSVersion.Version.Major >= 10;

        private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan RemoveTimeout = TimeSpan.FromMinutes(3);

        /// <summary>包全名只会有这些字符；其他的一律拒绝，免得拼进命令里出事。</summary>
        private static readonly Regex SafeFullName = new Regex(@"^[A-Za-z0-9.\-_~]+$");

        internal const string ListScript =
            "$ErrorActionPreference = 'SilentlyContinue'\n" +
            "[Console]::OutputEncoding = [Text.Encoding]::UTF8\n" +
            "$list = @(Get-AppxPackage -PackageTypeFilter Main | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and [string]$_.SignatureKind -ne 'System' } | ForEach-Object {\n" +
            "  [pscustomobject]@{ Name = $_.Name; FullName = $_.PackageFullName; Version = [string]$_.Version; Location = $_.InstallLocation }\n" +
            "})\n" +
            "ConvertTo-Json -InputObject $list -Compress\n";

        /// <summary>读取当前用户的商店应用（几秒钟）。不支持的系统返回空列表。</summary>
        public static List<InstalledApp> Scan(CancellationToken cancel = default(CancellationToken))
        {
            if (!Supported)
                return new List<InstalledApp>();
            var output = RunPowerShell(ListScript, ListTimeout, cancel, out var error, out var exitCode);
            if (exitCode != 0 && string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("读取 Windows 预装应用失败：" + FirstLine(error));
            var apps = new List<InstalledApp>();
            foreach (var package in ParseList(output))
            {
                cancel.ThrowIfCancellationRequested();
                apps.Add(ToApp(package));
            }
            return apps
                .GroupBy(a => a.PackageFullName, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        /// <summary>卸载一个商店应用（只对当前用户）。失败时抛出带原因的异常。</summary>
        public static Task RemoveAsync(InstalledApp app, CancellationToken cancel = default(CancellationToken))
        {
            var script = RemoveScript(app?.PackageFullName);
            return Task.Run(() =>
            {
                RunPowerShell(script, RemoveTimeout, cancel, out var error, out var exitCode);
                if (exitCode != 0)
                    throw new UninstallException("没有卸载成功：" + FirstLine(error));
            }, cancel);
        }

        internal static string RemoveScript(string packageFullName)
        {
            if (string.IsNullOrEmpty(packageFullName) || !SafeFullName.IsMatch(packageFullName))
                throw new UninstallException("这个应用的包名不正常，没有卸载。");
            return "$ErrorActionPreference = 'Stop'\n" +
                   "[Console]::OutputEncoding = [Text.Encoding]::UTF8\n" +
                   "try { Remove-AppxPackage -Package '" + packageFullName + "' } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }\n";
        }

        // ---- 解析 ----

        internal sealed class Package
        {
            public string Name;
            public string FullName;
            public string Version;
            public string Location;
        }

        /// <summary>解析 ListScript 的输出（JSON 数组）；格式不对的条目跳过。</summary>
        internal static List<Package> ParseList(string json)
        {
            var result = new List<Package>();
            json = json?.Trim().TrimStart('\uFEFF');
            if (string.IsNullOrEmpty(json))
                return result;
            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                var items = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToList()
                    : root.ValueKind == JsonValueKind.Object ? new List<JsonElement> { root } : new List<JsonElement>();
                foreach (var item in items)
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;
                    var p = new Package
                    {
                        Name = Str(item, "Name"),
                        FullName = Str(item, "FullName"),
                        Version = Str(item, "Version"),
                        Location = Str(item, "Location"),
                    };
                    if (string.IsNullOrEmpty(p.Name) || string.IsNullOrEmpty(p.FullName) || !SafeFullName.IsMatch(p.FullName))
                        continue;
                    result.Add(p);
                }
            }
            return result;
        }

        private static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;

        internal static InstalledApp ToApp(Package p)
        {
            var known = StoreAppCatalog.Find(p.Name);
            var manifest = ReadManifest(p.Location);
            var display = Resolve(manifest?.DisplayName, p);
            var publisher = Resolve(manifest?.PublisherDisplayName, p);
            return new InstalledApp
            {
                Name = known?.Name ?? (string.IsNullOrWhiteSpace(display) ? p.Name : display),
                Publisher = string.IsNullOrWhiteSpace(publisher) ? null : publisher,
                Version = p.Version,
                PackageFullName = p.FullName,
                PackageName = p.Name,
                KeyName = p.FullName,
                Description = known?.Description,
                KeepReason = known?.KeepReason,
                InstallLocation = AppScanner.ValidFolder(p.Location),
                IconFile = manifest?.Logo == null ? null : ResolveLogo(p.Location, manifest.Logo),
            };
        }

        internal sealed class Manifest
        {
            public string DisplayName;
            public string PublisherDisplayName;
            public string Logo;
        }

        private static Manifest ReadManifest(string location)
        {
            try
            {
                if (string.IsNullOrEmpty(location))
                    return null;
                var file = Path.Combine(location, "AppxManifest.xml");
                return File.Exists(file) ? ParseManifest(File.ReadAllText(file)) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>读 AppxManifest.xml 里 Properties 下的名字、发布者和图标（不管命名空间）。</summary>
        internal static Manifest ParseManifest(string xml)
        {
            var doc = XDocument.Parse(xml);
            var props = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Properties");
            if (props == null)
                return null;
            string Value(string name) => props.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();
            return new Manifest
            {
                DisplayName = Value("DisplayName"),
                PublisherDisplayName = Value("PublisherDisplayName"),
                Logo = Value("Logo"),
            };
        }

        /// <summary>“ms-resource:”开头的名字要从应用的资源里取当前语言的文字；取不到返回 null。</summary>
        private static string Resolve(string value, Package p)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            if (!value.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                return value;
            foreach (var source in ResourceSources(p.FullName, p.Name, value))
            {
                var text = LoadIndirect(source);
                if (!string.IsNullOrWhiteSpace(text) && !text.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                    return text.Trim();
            }
            return null;
        }

        /// <summary>SHLoadIndirectString 认的几种写法，按常见程度排列。</summary>
        internal static IEnumerable<string> ResourceSources(string fullName, string name, string value)
        {
            var key = value.Substring("ms-resource:".Length).Trim();
            string Wrap(string uri) => "@{" + fullName + "?" + uri + "}";
            if (key.StartsWith("//", StringComparison.Ordinal))
            {
                yield return Wrap("ms-resource:" + key);
                yield break;
            }
            if (key.StartsWith("/", StringComparison.Ordinal))
            {
                yield return Wrap("ms-resource://" + name + key);
                yield break;
            }
            if (key.IndexOf('/') >= 0)
            {
                yield return Wrap("ms-resource://" + name + "/" + key);
                yield return Wrap("ms-resource://" + name + "/resources/" + key);
                yield break;
            }
            yield return Wrap("ms-resource://" + name + "/resources/" + key);
            yield return Wrap("ms-resource://" + name + "/" + key);
        }

        /// <summary>
        /// 清单里的图标是“Assets\StoreLogo.png”，实际文件常带缩放后缀（StoreLogo.scale-100.png）。
        /// 优先原名，其次 scale-100、其他缩放；高对比度版不用。找不到返回 null。
        /// </summary>
        internal static string ResolveLogo(string location, string logo)
        {
            try
            {
                if (string.IsNullOrEmpty(location) || string.IsNullOrEmpty(logo) || Path.IsPathRooted(logo) || logo.Contains(".."))
                    return null;
                var exact = Path.Combine(location, logo);
                if (File.Exists(exact))
                    return exact;
                var dir = Path.GetDirectoryName(exact);
                if (dir == null || !Directory.Exists(dir))
                    return null;
                var stem = Path.GetFileNameWithoutExtension(logo);
                var ext = Path.GetExtension(logo);
                var candidates = Directory.GetFiles(dir, stem + ".*" + ext)
                    .Where(f => Path.GetFileName(f).IndexOf("contrast", StringComparison.OrdinalIgnoreCase) < 0)
                    .ToList();
                return candidates.FirstOrDefault(f => Path.GetFileName(f).IndexOf("scale-100", StringComparison.OrdinalIgnoreCase) >= 0)
                       ?? candidates.OrderBy(f => f.Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            }
            catch (Exception)
            {
                return null;
            }
        }

        // ---- 运行 PowerShell ----

        private static string PowerShellPath()
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            // 32 位进程在 64 位系统上要走 Sysnative，才能用到 64 位的 PowerShell 和 Appx 模块
            var system = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
                ? Path.Combine(windows, "Sysnative")
                : Environment.SystemDirectory;
            return Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe");
        }

        private static string RunPowerShell(string script, TimeSpan timeout, CancellationToken cancel, out string error, out int exitCode)
        {
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var info = new ProcessStartInfo(PowerShellPath(), "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            using (var process = Process.Start(info))
            {
                if (process == null)
                    throw new InvalidOperationException("PowerShell 没有启动。");
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                var deadline = DateTime.UtcNow + timeout;
                while (!process.WaitForExit(200))
                {
                    if (cancel.IsCancellationRequested || DateTime.UtcNow > deadline)
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch (Exception)
                        {
                        }
                        cancel.ThrowIfCancellationRequested();
                        throw new TimeoutException("PowerShell 太久没有响应。");
                    }
                }
                process.WaitForExit();
                exitCode = process.ExitCode;
                error = stderr.Result;
                return stdout.Result;
            }
        }

        private static string FirstLine(string text)
        {
            var line = (text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
            return string.IsNullOrEmpty(line) ? "PowerShell 没有给出原因。" : line.TrimEnd('。', '.') + "。";
        }

        private static string LoadIndirect(string source)
        {
            try
            {
                var buffer = new StringBuilder(512);
                return SHLoadIndirectString(source, buffer, buffer.Capacity, IntPtr.Zero) == 0 ? buffer.ToString() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int SHLoadIndirectString(string source, StringBuilder output, int outputSize, IntPtr reserved);
    }
}
