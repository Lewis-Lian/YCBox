using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace YCBox.Core.Pdf
{
    /// <summary>
    /// YCBox 以管理员身份运行时，Office 转换交给 YCBox.OfficeWorker.exe（普通权限）去做：
    /// 管理员身份启动的 Office 365 常常一启动就退出（“所要求的对象不存在”）。
    /// 文件先复制到用户临时文件夹（顺便去掉“来自网络”的标记，避免受保护的视图），转好后再移到目标位置。
    /// </summary>
    public static class OfficeWorker
    {
        public const string ExeName = "YCBox.OfficeWorker.exe";
        private const string TraceName = "trace.txt";

        private static readonly string[] OfficeProcesses = { "WINWORD", "EXCEL", "POWERPNT", "wps", "et", "wpp" };

        /// <summary>测试用：设为 false 时总在本进程里做。</summary>
        internal static bool Enabled { get; set; } = true;

        /// <summary>交给转换程序做；不需要（没以管理员身份运行）或启动不了时返回 false，由调用方在本进程里做。</summary>
        internal static bool TryRun(string mode, string input, string output, CancellationToken cancel)
        {
            if (!Enabled || !UnelevatedProcess.CurrentIsElevated())
            {
                OfficeTrace.Add("不是管理员身份，直接在本进程转换");
                return false;
            }
            var exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ExeName);
            if (!File.Exists(exe))
            {
                OfficeTrace.Add("没有 " + ExeName + "，改在本进程转换");
                return false;
            }

            var work = Path.Combine(Path.GetTempPath(), "YCBox-office-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(work);
            try
            {
                var copy = Path.Combine(work, Path.GetFileName(input));
                File.Copy(input, copy);
                File.SetAttributes(copy, FileAttributes.Normal);
                NativeMethods.DeleteFile(copy + ":Zone.Identifier");
                var tempOut = Path.Combine(work, "out" + Path.GetExtension(output));
                var result = Path.Combine(work, "result.txt");

                var before = new HashSet<int>();
                foreach (var name in OfficeProcesses)
                    foreach (var p in Process.GetProcessesByName(name))
                    {
                        before.Add(p.Id);
                        p.Dispose();
                    }

                using (var worker = UnelevatedProcess.Start(exe, Quote(mode) + " " + Quote(copy) + " " + Quote(tempOut) + " " + Quote(result)))
                {
                    if (worker == null)
                    {
                        OfficeTrace.Add("普通权限启动失败，改在本进程转换");
                        return false;
                    }
                    OfficeTrace.Add("已用普通权限启动转换程序");
                    var limit = OfficeConverter.Timeout + TimeSpan.FromMinutes(1);
                    var watch = Stopwatch.StartNew();
                    while (!worker.WaitForExit(300))
                    {
                        if (!cancel.IsCancellationRequested && watch.Elapsed < limit)
                            continue;
                        worker.Kill();
                        KillNew(before);
                        cancel.ThrowIfCancellationRequested();
                        throw new PdfToolException("超过 " + (int)OfficeConverter.Timeout.TotalMinutes + " 分钟没完成，已停止。");
                    }
                    OfficeTrace.Add("转换程序退出，代码 " + worker.ExitCode);
                }
                OfficeTrace.Merge(Path.Combine(work, TraceName));

                var lines = File.Exists(result) ? File.ReadAllLines(result, Encoding.UTF8) : new string[0];
                if (lines.Length > 0 && lines[0] == "ok" && File.Exists(tempOut))
                {
                    var folder = Path.GetDirectoryName(output);
                    if (!string.IsNullOrEmpty(folder))
                        Directory.CreateDirectory(folder);
                    try
                    {
                        if (File.Exists(output))
                            File.Delete(output);
                        File.Move(tempOut, output);
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        throw new PdfToolException("没有权限写入 " + folder + "，请换个保存位置。", ex);
                    }
                    return true;
                }
                var message = lines.Length > 1 ? string.Join(" ", lines, 1, lines.Length - 1).Trim() : "";
                throw new PdfToolException(message.Length > 0 ? message : "转换没有完成。");
            }
            finally
            {
                try
                {
                    Directory.Delete(work, true);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
        }

        /// <summary>转换程序的入口：参数是 模式 输入 输出 结果文件。结果文件第一行 ok 或 error，第二行起是给用户看的话。</summary>
        public static int RunJob(string[] args)
        {
            if (args.Length != 4)
                return 2;
            string mode = args[0], input = args[1], output = args[2], result = args[3];
            OfficeTrace.Begin("转换程序 " + mode);
            string error = null;
            try
            {
                if (mode == "pdftoword")
                    OfficeConverter.PdfToWordHere(input, output, CancellationToken.None);
                else
                    OfficeConverter.ToPdfHere(OfficeConverter.Detect(), input, output, CancellationToken.None);
            }
            catch (PdfToolException ex)
            {
                error = ex.Message;
                OfficeTrace.Error("转换", ex.InnerException ?? ex);
            }
            catch (Exception ex)
            {
                error = "转换失败：" + ex.Message;
                OfficeTrace.Error("转换", ex);
            }
            OfficeTrace.SaveTo(Path.Combine(Path.GetDirectoryName(result) ?? "", TraceName));
            File.WriteAllText(result, error == null ? "ok\n" : "error\n" + error, new UTF8Encoding(false));
            return error == null ? 0 : 1;
        }

        private static string Quote(string arg) => "\"" + arg.Replace("\"", "\\\"") + "\"";

        private static void KillNew(HashSet<int> before)
        {
            foreach (var name in OfficeProcesses)
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (!before.Contains(p.Id))
                            p.Kill();
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                    {
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }
        }

        private static class NativeMethods
        {
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool DeleteFile(string path);
        }
    }
}
