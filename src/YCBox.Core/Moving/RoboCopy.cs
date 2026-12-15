using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace YCBox.Core.Moving
{
    /// <summary>
    /// 用系统自带的 robocopy 复制文件夹（Win7 起都有）：支持超长路径、隐藏和系统文件、保留时间和属性，
    /// 遇到问题会重试并报告，比自己逐个复制可靠。
    /// </summary>
    internal static class RoboCopy
    {
        /// <param name="merge">合并模式：只复制比目标新的文件（修复被软件更新冲掉的链接时用）。</param>
        public static void Run(string source, string target, bool merge, Action<long> copiedBytes, CancellationToken token)
        {
            var exe = Path.Combine(Environment.SystemDirectory, "robocopy.exe");
            if (!File.Exists(exe))
                throw new MoveException("系统里找不到 robocopy（Windows 自带的复制工具），无法搬家。");

            // 路径结尾不能有 \，否则会把后面的引号转义掉
            var args = Quote(source.TrimEnd('\\')) + " " + Quote(target.TrimEnd('\\'))
                       + " /E /COPY:DAT /DCOPY:T /R:1 /W:1 /XJ /NP /NJH /NJS /NDL /BYTES /FP"
                       + (merge ? " /XO" : "");
            var info = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
            };

            var errors = new List<string>();
            long total = 0;
            using (var process = new Process { StartInfo = info })
            {
                process.OutputDataReceived += (s, e) =>
                {
                    if (string.IsNullOrWhiteSpace(e.Data))
                        return;
                    if (e.Data.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0 || e.Data.Contains("错误"))
                    {
                        lock (errors)
                        {
                            if (errors.Count < 5)
                                errors.Add(e.Data.Trim());
                        }
                        return;
                    }
                    // 每个文件一行：“  新文件  12345  C:\路径”，数字就是大小
                    foreach (var part in e.Data.Split(new[] { '\t' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (long.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var size))
                        {
                            copiedBytes?.Invoke(Interlocked.Add(ref total, size));
                            break;
                        }
                    }
                };
                process.ErrorDataReceived += (s, e) => { };
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                while (!process.WaitForExit(200))
                {
                    if (token.IsCancellationRequested)
                    {
                        try
                        {
                            process.Kill();
                            process.WaitForExit(5000);
                        }
                        catch (Exception)
                        {
                            // 已经结束
                        }
                        token.ThrowIfCancellationRequested();
                    }
                }
                process.WaitForExit();
                // 0~7 都算成功（复制了 / 没东西可复制 / 目标有多余文件），8 起是有文件没复制成功
                if (process.ExitCode >= 8)
                {
                    string detail;
                    lock (errors)
                        detail = errors.Count == 0 ? "" : "\n" + string.Join("\n", errors);
                    throw new MoveException("有文件没能复制过去（可能正在被使用，或没有权限）。" + detail);
                }
            }
        }

        private static string Quote(string path) => "\"" + path + "\"";
    }
}
