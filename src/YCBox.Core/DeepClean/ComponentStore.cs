using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace YCBox.Core.DeepClean
{
    /// <summary>系统组件（WinSxS）的分析结果。</summary>
    public sealed class ComponentStoreInfo
    {
        /// <summary>组件存储实际占用。</summary>
        public long ActualBytes { get; internal set; }

        /// <summary>备份和已禁用的功能（不等于能清掉的大小）。</summary>
        public long BackupBytes { get; internal set; }

        /// <summary>可回收的程序包数：被新补丁替换掉的旧组件。</summary>
        public int ReclaimablePackages { get; internal set; }

        /// <summary>DISM 是否建议清理。</summary>
        public bool CleanupRecommended { get; internal set; }

        public bool WorthCleaning => CleanupRecommended || ReclaimablePackages > 0;
    }

    /// <summary>
    /// 用系统自带的 DISM 分析、清理 WinSxS 里被新补丁替换掉的旧组件（/StartComponentCleanup，不加 /ResetBase）。
    /// 需要 Windows 8.1 以上；Win7、Win8 上 DISM 不认识这些参数，分析失败就不显示这一项。
    /// 输出加 /English，免得按系统语言解析。
    /// </summary>
    public static class ComponentStore
    {
        /// <summary>CBS_E_PENDING：有更新等待重启。</summary>
        private const int PendingReboot = unchecked((int)0x800F0806);

        private const int ElevationRequired = 740;

        internal static string DismPath()
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            // 32 位进程在 64 位系统上要用 Sysnative 下的 64 位 DISM，否则会报“不能用 32 位 DISM 维护 64 位系统”
            var system = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
                ? Path.Combine(windows, "Sysnative")
                : Environment.SystemDirectory;
            return Path.Combine(system, "dism.exe");
        }

        /// <summary>分析组件存储（只读，机械硬盘上可能要几分钟）。失败或系统不支持时返回 null。</summary>
        public static ComponentStoreInfo Analyze(CancellationToken token)
        {
            try
            {
                var code = Run("/English /Online /Cleanup-Image /AnalyzeComponentStore", token, null, out var output);
                return code == 0 ? ParseAnalysis(output) : null;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>清理被替换掉的旧组件，返回腾出的空间（按系统盘可用空间的变化算）。</summary>
        public static long Cleanup(CancellationToken token, IProgress<int> progress)
        {
            var before = FreeSpace();
            var code = Run("/English /Online /Cleanup-Image /StartComponentCleanup", token, progress, out var output);
            if (code == PendingReboot)
                throw new InvalidOperationException("有更新等待重启，重启电脑后再清理");
            if (code == ElevationRequired)
                throw new InvalidOperationException("需要管理员权限");
            if (code != 0)
                throw new InvalidOperationException("DISM 返回错误代码 0x" + code.ToString("X8"));
            var freed = FreeSpace() - before;
            return freed > 0 ? freed : 0;
        }

        private static long FreeSpace()
        {
            try
            {
                var root = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                return new DriveInfo(root).AvailableFreeSpace;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static readonly Regex Line = new Regex(@"^\s*(?<key>[^:\r\n]+?)\s*:\s*(?<value>.+?)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        private static readonly Regex Size = new Regex(@"^(?<n>\d+(?:[.,]\d+)?)\s*(?<unit>bytes|KB|MB|GB|TB)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Percent = new Regex(@"(\d{1,3}(?:[.,]\d)?)%", RegexOptions.CultureInvariant);

        internal static ComponentStoreInfo ParseAnalysis(string output)
        {
            var info = new ComponentStoreInfo();
            var found = false;
            foreach (Match m in Line.Matches(output ?? ""))
            {
                var key = m.Groups["key"].Value;
                var value = m.Groups["value"].Value;
                if (key.StartsWith("Actual Size of Component Store", StringComparison.OrdinalIgnoreCase))
                {
                    info.ActualBytes = ParseSize(value);
                    found = true;
                }
                else if (key.StartsWith("Backups and Disabled Features", StringComparison.OrdinalIgnoreCase))
                    info.BackupBytes = ParseSize(value);
                else if (key.StartsWith("Number of Reclaimable Packages", StringComparison.OrdinalIgnoreCase))
                    info.ReclaimablePackages = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
                else if (key.StartsWith("Component Store Cleanup Recommended", StringComparison.OrdinalIgnoreCase))
                    info.CleanupRecommended = value.StartsWith("Yes", StringComparison.OrdinalIgnoreCase);
            }
            return found ? info : null;
        }

        internal static long ParseSize(string text)
        {
            var m = Size.Match((text ?? "").Trim());
            if (!m.Success)
                return 0;
            var n = double.Parse(m.Groups["n"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            switch (m.Groups["unit"].Value.ToUpperInvariant())
            {
                case "KB": n *= 1L << 10; break;
                case "MB": n *= 1L << 20; break;
                case "GB": n *= 1L << 30; break;
                case "TB": n *= 1L << 40; break;
            }
            return (long)n;
        }

        /// <summary>DISM 的进度条：“[=====   42.0%    ]”，取最后一个百分数。</summary>
        internal static int? LastPercent(string text)
        {
            var ms = Percent.Matches(text ?? "");
            if (ms.Count == 0)
                return null;
            var v = double.Parse(ms[ms.Count - 1].Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            return (int)Math.Max(0, Math.Min(100, v));
        }

        /// <summary>运行 DISM；不能中途杀掉（会弄坏组件存储），取消只在开始前生效。</summary>
        private static int Run(string arguments, CancellationToken token, IProgress<int> progress, out string output)
        {
            token.ThrowIfCancellationRequested();
            var info = new ProcessStartInfo(DismPath(), arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            var all = new StringBuilder();
            using (var process = Process.Start(info))
            {
                if (process == null)
                    throw new InvalidOperationException("DISM 没有启动");
                var stderr = process.StandardError.ReadToEndAsync();
                var buffer = new char[256];
                var recent = new StringBuilder();
                int read;
                int? last = null;
                // 进度条用回车刷新同一行，按块读才能及时拿到
                while ((read = process.StandardOutput.Read(buffer, 0, buffer.Length)) > 0)
                {
                    all.Append(buffer, 0, read);
                    if (progress == null)
                        continue;
                    recent.Append(buffer, 0, read);
                    if (recent.Length > 400)
                        recent.Remove(0, recent.Length - 200);
                    var p = LastPercent(recent.ToString());
                    if (p.HasValue && p != last)
                    {
                        last = p;
                        progress.Report(p.Value);
                    }
                }
                process.WaitForExit();
                all.Append(stderr.Result);
                output = all.ToString();
                return process.ExitCode;
            }
        }
    }
}
