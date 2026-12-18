using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using YCBox.Core.Tools;

namespace YCBox.Core.Pdf
{
    /// <summary>
    /// 没装 Office 和 WPS 时，用“常用工具”里下载的 LibreOffice 转换（soffice --headless --convert-to）。
    /// 用自己的配置文件夹，不影响用户自己装的 LibreOffice；转换在临时文件夹里做，成功后再移到目标位置。
    /// </summary>
    public static class LibreOfficeConverter
    {
        private static ToolDefinition Tool => ToolCatalog.LibreOffice;

        /// <summary>已经下载好，可以用。</summary>
        public static bool IsReady
        {
            get
            {
                try
                {
                    return Tool.IsSupported && Tool.IsDownloaded;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>本机能不能下载（系统支持）。</summary>
        public static bool CanDownload => Tool.IsSupported;

        public static string SizeText => Tool.SizeText;

        /// <summary>Word / Excel / PPT 等转 PDF。</summary>
        public static void ToPdf(string input, string output, CancellationToken cancel)
        {
            Convert(input, output, "pdf", null, cancel);
        }

        /// <summary>PDF 转 Word（LibreOffice 把每页拆成文本框，版面复杂时效果一般）。</summary>
        public static void PdfToWord(string input, string output, CancellationToken cancel)
        {
            Convert(input, output, "docx:\"MS Word 2007 XML\"", "writer_pdf_import", cancel);
        }

        private static void Convert(string input, string output, string format, string importFilter, CancellationToken cancel)
        {
            if (!IsReady)
                throw new PdfToolException("请先下载 LibreOffice。");
            var exe = Tool.ExePath;
            var work = Path.Combine(Path.GetTempPath(), "YCBox-lo-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var outDir = Path.Combine(work, "out");
            Directory.CreateDirectory(outDir);
            try
            {
                // 输入改成简单的名字：避免文件名里的特殊字符让命令行出问题
                var copy = Path.Combine(work, "input" + Path.GetExtension(input).ToLowerInvariant());
                File.Copy(input, copy);
                File.SetAttributes(copy, FileAttributes.Normal);

                var profile = new Uri(AppPaths.Data("LibreOffice")).AbsoluteUri;
                var args = "-env:UserInstallation=" + profile
                    + " --headless --invisible --norestore --nologo --nodefault --nolockcheck"
                    + (importFilter == null ? "" : " --infilter=" + importFilter)
                    + " --convert-to " + format
                    + " --outdir \"" + outDir + "\" \"" + copy + "\"";
                OfficeTrace.Add("LibreOffice " + (Tool.DownloadedVersion ?? "?") + "：" + args);

                var info = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(exe),
                };
                using (var p = Process.Start(info))
                {
                    var watch = Stopwatch.StartNew();
                    while (!p.WaitForExit(300))
                    {
                        if (!cancel.IsCancellationRequested && watch.Elapsed < OfficeConverter.Timeout)
                            continue;
                        KillOurs();
                        cancel.ThrowIfCancellationRequested();
                        throw new PdfToolException("超过 " + (int)OfficeConverter.Timeout.TotalMinutes + " 分钟没完成，已停止。");
                    }
                    OfficeTrace.Add("LibreOffice 退出，代码 " + p.ExitCode);
                }

                var result = Directory.GetFiles(outDir).FirstOrDefault();
                if (result == null)
                    throw new PdfToolException("LibreOffice 没有转换成功，文件可能有密码或已损坏。");

                var folder = Path.GetDirectoryName(output);
                if (!string.IsNullOrEmpty(folder))
                    Directory.CreateDirectory(folder);
                try
                {
                    if (File.Exists(output))
                        File.Delete(output);
                    File.Move(result, output);
                }
                catch (UnauthorizedAccessException ex)
                {
                    throw new PdfToolException("没有权限写入 " + folder + "，请换个保存位置。", ex);
                }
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

        /// <summary>结束我们这份 LibreOffice 的进程（soffice.exe 会再开一个 soffice.bin）。用户自己装的 LibreOffice 不动。</summary>
        private static void KillOurs()
        {
            var root = Path.GetFullPath(Tool.ToolDir).TrimEnd('\\') + "\\";
            foreach (var name in new[] { "soffice", "soffice.bin" })
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        var path = p.MainModule?.FileName;
                        if (path != null && path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                            p.Kill();
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception || ex is NotSupportedException)
                    {
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }
        }
    }
}
