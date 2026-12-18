using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace YCBox.Core.Pdf
{
    /// <summary>Office 文档的种类。</summary>
    public enum OfficeKind
    {
        Word,
        Excel,
        PowerPoint,
    }

    /// <summary>本机装了哪些能拿来转换的办公软件。</summary>
    public sealed class OfficeInfo
    {
        /// <summary>Word 的主版本号（15 = 2013，16 = 2016 及以后），没装是 0。</summary>
        public int WordVersion { get; internal set; }
        public bool HasWord { get; internal set; }
        public bool HasExcel { get; internal set; }
        public bool HasPowerPoint { get; internal set; }
        public bool HasWpsWriter { get; internal set; }
        public bool HasWpsSheet { get; internal set; }
        public bool HasWpsSlides { get; internal set; }

        /// <summary>装了 Office，但它的调用接口被 WPS 占用了（WPS 的“兼容第三方系统和软件”）。</summary>
        public bool TakenByWps { get; internal set; }

        /// <summary>“常用工具”里下载好了 LibreOffice（没有 Office 和 WPS 时用它）。</summary>
        public bool HasLibreOffice { get; internal set; }

        /// <summary>Word 2013 起才能直接打开 PDF（“PDF 重排”）。读不出版本号时也让用户试。</summary>
        public bool CanPdfToWordWithWord => HasWord && (WordVersion >= 15 || WordVersion == 0);

        public bool CanPdfToWord => CanPdfToWordWithWord || HasLibreOffice;

        /// <summary>装了 Office 或 WPS（不算 LibreOffice）。</summary>
        public bool HasOfficeOrWps(OfficeKind kind)
        {
            switch (kind)
            {
                case OfficeKind.Word: return HasWord || HasWpsWriter;
                case OfficeKind.Excel: return HasExcel || HasWpsSheet;
                default: return HasPowerPoint || HasWpsSlides;
            }
        }

        public bool CanToPdf(OfficeKind kind) => HasOfficeOrWps(kind) || HasLibreOffice;

        /// <summary>转这一类文档会用哪个软件（给界面显示）。</summary>
        public string EngineName(OfficeKind kind)
        {
            string name;
            switch (kind)
            {
                case OfficeKind.Word: name = HasWord ? "Microsoft Word" : HasWpsWriter ? "WPS 文字" : null; break;
                case OfficeKind.Excel: name = HasExcel ? "Microsoft Excel" : HasWpsSheet ? "WPS 表格" : null; break;
                default: name = HasPowerPoint ? "Microsoft PowerPoint" : HasWpsSlides ? "WPS 演示" : null; break;
            }
            return name ?? (HasLibreOffice ? "LibreOffice" : null);
        }
    }

    /// <summary>
    /// 借用本机已经装好的 Microsoft Office 或 WPS 做格式转换（和 Office 里“另存为 PDF”是同一个功能），
    /// 文件不出本机。在后台开一个看不见的 Word/Excel/PowerPoint，转完关掉；用户自己开着的文档不受影响。
    /// 用 dynamic 调 COM，不需要随程序带 Office 的互操作程序集，装的是哪个版本都能用。
    /// </summary>
    public static class OfficeConverter
    {
        private static readonly string[] WordExtensions = { ".doc", ".docx", ".docm", ".dot", ".dotx", ".rtf", ".odt", ".wps", ".wpt" };
        private static readonly string[] ExcelExtensions = { ".xls", ".xlsx", ".xlsm", ".xlsb", ".csv", ".ods", ".et", ".ett" };
        private static readonly string[] PowerPointExtensions = { ".ppt", ".pptx", ".pptm", ".pps", ".ppsx", ".odp", ".dps", ".dpt" };

        /// <summary>这些是 WPS 自己的格式，优先交给 WPS。</summary>
        private static readonly string[] WpsOwnExtensions = { ".wps", ".wpt", ".et", ".ett", ".dps", ".dpt" };

        /// <summary>转一个文件最多等多久；超时就结束本次开的后台进程（Office 弹出看不见的对话框时会一直卡着）。</summary>
        public static TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

        /// <summary>打开文档时传一个假密码：有密码的文档直接报错，而不是弹出看不见的密码框把转换卡住；没密码的文档会忽略它。</summary>
        private const string NoPassword = "ycbox-no-password";

        public static IEnumerable<string> Extensions(OfficeKind kind)
        {
            switch (kind)
            {
                case OfficeKind.Word: return WordExtensions;
                case OfficeKind.Excel: return ExcelExtensions;
                default: return PowerPointExtensions;
            }
        }

        /// <summary>按扩展名判断是哪类文档；不是 Office 文档返回 null。</summary>
        public static OfficeKind? KindOf(string path)
        {
            var ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            if (WordExtensions.Contains(ext))
                return OfficeKind.Word;
            if (ExcelExtensions.Contains(ext))
                return OfficeKind.Excel;
            if (PowerPointExtensions.Contains(ext))
                return OfficeKind.PowerPoint;
            return null;
        }

        /// <summary>看注册表里有没有这些软件的自动化接口（不启动它们）。</summary>
        public static OfficeInfo Detect()
        {
            var info = new OfficeInfo
            {
                HasWord = HasProgId("Word.Application"),
                HasExcel = HasProgId("Excel.Application"),
                HasPowerPoint = HasProgId("PowerPoint.Application"),
                HasWpsWriter = HasProgId("KWps.Application"),
                HasWpsSheet = HasProgId("KET.Application"),
                HasWpsSlides = HasProgId("KWPP.Application"),
            };
            // WPS 开着“兼容第三方系统和软件”时会把 Word.Application 等接口指向自己，这时调用“Word”其实开的是 WPS，
            // 而且一启动就退出（“所要求的对象不存在”）。这种情况直接用 WPS 自己的接口。
            if (info.HasWord && IsKingsoft(ServerExe("Word.Application")))
            {
                info.HasWord = false;
                info.HasWpsWriter = true;
                info.TakenByWps = true;
            }
            if (info.HasExcel && IsKingsoft(ServerExe("Excel.Application")))
            {
                info.HasExcel = false;
                info.HasWpsSheet = true;
                info.TakenByWps = true;
            }
            if (info.HasPowerPoint && IsKingsoft(ServerExe("PowerPoint.Application")))
            {
                info.HasPowerPoint = false;
                info.HasWpsSlides = true;
                info.TakenByWps = true;
            }
            if (info.HasWord)
                info.WordVersion = ProgIdVersion("Word.Application");
            info.HasLibreOffice = LibreOfficeConverter.IsReady;
            return info;
        }

        private static bool HasProgId(string progId)
        {
            try
            {
                using (var key = Registry.ClassesRoot.OpenSubKey(progId + "\\CLSID"))
                    return key?.GetValue(null) is string clsid && clsid.Length > 0;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
            {
                return false;
            }
        }

        /// <summary>
        /// Word 的主版本号。先看 HKCR\Word.Application\CurVer（“Word.Application.16”）；
        /// Office 365 等即点即用版有时没有这一项，再看自动化接口指向的 WINWORD.EXE 的文件版本，最后看即点即用的配置。
        /// </summary>
        internal static int ProgIdVersion(string progId)
        {
            var v = Safe(() =>
            {
                using (var key = Registry.ClassesRoot.OpenSubKey(progId + "\\CurVer"))
                    return ParseCurVer(key?.GetValue(null) as string);
            });
            if (v > 0)
                return v;
            v = Safe(() => ServerExeVersion(progId));
            if (v > 0)
                return v;
            return Safe(() =>
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Office\ClickToRun\Configuration"))
                    return ParseCurVer("x." + ((key?.GetValue("VersionToReport") as string) ?? "").Split('.')[0]);
            });
        }

        /// <summary>ProgID 指向的 exe 的文件主版本号。</summary>
        private static int ServerExeVersion(string progId)
        {
            var exe = ServerExe(progId);
            return exe != null && File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileMajorPart : 0;
        }

        /// <summary>ProgID → CLSID → LocalServer32 里的 exe 路径（64 位、32 位注册表都看），读不到返回 null。</summary>
        internal static string ServerExe(string progId)
        {
            try
            {
                string clsid;
                using (var key = Registry.ClassesRoot.OpenSubKey(progId + "\\CLSID"))
                    clsid = key?.GetValue(null) as string;
                if (string.IsNullOrEmpty(clsid))
                    return null;
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    using (var root = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, view))
                    using (var key = root.OpenSubKey("CLSID\\" + clsid + "\\LocalServer32"))
                    {
                        var exe = ExePath(key?.GetValue(null) as string);
                        if (exe != null)
                            return exe;
                    }
                }
                return null;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException || ex is ArgumentException)
            {
                return null;
            }
        }

        /// <summary>是不是金山 WPS 的程序。</summary>
        internal static bool IsKingsoft(string exe)
        {
            if (string.IsNullOrEmpty(exe))
                return false;
            var name = Path.GetFileName(exe).ToLowerInvariant();
            return name == "wps.exe" || name == "et.exe" || name == "wpp.exe" || name == "ksolaunch.exe" || name == "wpscloudsvr.exe"
                || exe.IndexOf("kingsoft", StringComparison.OrdinalIgnoreCase) >= 0
                || exe.IndexOf("WPS Office", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>“"C:\...\WINWORD.EXE" /Automation” 或 “C:\...\WINWORD.EXE /Automation” → exe 路径。</summary>
        internal static string ExePath(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return null;
            command = command.Trim();
            if (command.StartsWith("\"", StringComparison.Ordinal))
            {
                var end = command.IndexOf('"', 1);
                return end > 1 ? command.Substring(1, end - 1) : null;
            }
            var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            return exe > 0 ? command.Substring(0, exe + 4) : command;
        }

        private static int Safe(Func<int> read)
        {
            try
            {
                return read();
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException || ex is ArgumentException)
            {
                return 0;
            }
        }

        internal static int ParseCurVer(string curVer)
        {
            if (string.IsNullOrEmpty(curVer))
                return 0;
            var dot = curVer.LastIndexOf('.');
            return dot >= 0 && int.TryParse(curVer.Substring(dot + 1), out var v) ? v : 0;
        }

        // ================= 转换 =================

        /// <summary>Word / Excel / PPT（或 WPS 对应格式）转 PDF。</summary>
        public static void ToPdf(OfficeInfo office, string input, string output, CancellationToken cancel = default(CancellationToken))
        {
            if (KindOf(input) == null)
                throw new PdfToolException(Path.GetFileName(input) + " 不是 Word、Excel 或 PPT 文档。");
            if (!File.Exists(input))
                throw new PdfToolException("找不到文件：" + input);
            Traced("转 PDF：" + Path.GetFileName(input), () =>
            {
                if (!office.HasOfficeOrWps(KindOf(input).Value) && office.HasLibreOffice)
                    LibreOfficeConverter.ToPdf(input, output, cancel);
                else if (!OfficeWorker.TryRun("topdf", input, output, cancel))
                    ToPdfHere(office, input, output, cancel);
            });
        }

        /// <summary>记下这次转换的每一步，结束后写进 office.log。</summary>
        private static void Traced(string what, Action action)
        {
            OfficeTrace.Begin(what);
            try
            {
                action();
                OfficeTrace.Add("完成");
            }
            catch (Exception ex)
            {
                OfficeTrace.Error("转换", ex);
                if (ex.InnerException != null)
                    OfficeTrace.Error("  原因", ex.InnerException);
                throw;
            }
            finally
            {
                OfficeTrace.Flush();
            }
        }

        /// <summary>在本进程里调用 Office 转 PDF。</summary>
        internal static void ToPdfHere(OfficeInfo office, string input, string output, CancellationToken cancel)
        {
            var kind = KindOf(input) ?? throw new PdfToolException(Path.GetFileName(input) + " 不是 Word、Excel 或 PPT 文档。");
            if (!File.Exists(input))
                throw new PdfToolException("找不到文件：" + input);
            var ext = Path.GetExtension(input).ToLowerInvariant();
            var preferWps = WpsOwnExtensions.Contains(ext);

            switch (kind)
            {
                case OfficeKind.Word:
                {
                    var useWps = office.HasWpsWriter && (preferWps || !office.HasWord);
                    if (!useWps && !office.HasWord)
                        throw new PdfToolException("没有找到 Word 或 WPS。");
                    WriteVia(output, ".pdf", temp => Run(useWps ? "KWps.Application" : "Word.Application", useWps ? "wps" : "WINWORD",
                        app => WordToPdf(app, input, temp), cancel));
                    break;
                }
                case OfficeKind.Excel:
                {
                    var useWps = office.HasWpsSheet && (preferWps || !office.HasExcel);
                    if (!useWps && !office.HasExcel)
                        throw new PdfToolException("没有找到 Excel 或 WPS。");
                    WriteVia(output, ".pdf", temp => Run(useWps ? "KET.Application" : "Excel.Application", useWps ? "et" : "EXCEL",
                        app => ExcelToPdf(app, input, temp), cancel));
                    break;
                }
                default:
                {
                    var useWps = office.HasWpsSlides && (preferWps || !office.HasPowerPoint);
                    if (!useWps && !office.HasPowerPoint)
                        throw new PdfToolException("没有找到 PowerPoint 或 WPS。");
                    WriteVia(output, ".pdf", temp => Run(useWps ? "KWPP.Application" : "PowerPoint.Application", useWps ? "wpp" : "POWERPNT",
                        app => PowerPointToPdf(app, input, temp), cancel));
                    break;
                }
            }
        }

        /// <summary>借 Word 2013 及以上打开 PDF（Word 自己的“PDF 重排”），另存为 docx。版面复杂时会有走样。</summary>
        public static void PdfToWord(OfficeInfo office, string input, string output, CancellationToken cancel = default(CancellationToken))
        {
            if (!office.CanPdfToWord)
                throw new PdfToolException("需要 Word 2013 或更新版本。");
            if (!File.Exists(input))
                throw new PdfToolException("找不到文件：" + input);
            Traced("PDF 转 Word：" + Path.GetFileName(input), () =>
            {
                if (!office.CanPdfToWordWithWord)
                    LibreOfficeConverter.PdfToWord(input, output, cancel);
                else if (!OfficeWorker.TryRun("pdftoword", input, output, cancel))
                    PdfToWordHere(input, output, cancel);
            });
        }

        /// <summary>在本进程里调用 Word 把 PDF 另存为 docx。</summary>
        internal static void PdfToWordHere(string input, string output, CancellationToken cancel)
        {
            WriteVia(output, ".docx", temp => Run("Word.Application", "WINWORD", app =>
            {
                PrepareWord(app);
                dynamic doc = null;
                try
                {
                    doc = OpenWord(app, input);
                    OfficeTrace.Add("另存为 docx");
                    // wdFormatDocumentDefault = 16（docx）
                    doc.SaveAs2(temp, 16);
                }
                finally
                {
                    CloseWord(app, doc);
                }
            }, cancel));
        }

        private static void PrepareWord(dynamic app)
        {
            Try(() => app.Visible = false);
            // wdAlertsNone：不弹“Word 将把 PDF 转换为可编辑的文档”之类的提示
            Try(() => app.DisplayAlerts = 0);
            Try(() => app.Options.DoNotPromptForConvert = true);
            Try(() => app.Options.ConfirmConversions = false);
        }

        private static dynamic OpenWord(dynamic app, string input)
        {
            OfficeTrace.Add("打开文档");
            var missing = Type.Missing;
            // FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument, PasswordTemplate, Revert,
            // WritePasswordDocument, WritePasswordTemplate, Format, Encoding, Visible
            return app.Documents.Open(input, false, true, false, NoPassword, NoPassword, false, missing, missing, missing, missing, false);
        }

        private static void CloseWord(dynamic app, dynamic doc)
        {
            if (doc != null)
            {
                // wdDoNotSaveChanges = 0
                Try(() => doc.Close(0));
                Release(doc);
            }
            // 用户自己也开着文档（Word 把文档开在了同一个进程里）就不退出
            var others = 0;
            Try(() => others = (int)app.Documents.Count);
            if (others == 0)
                Try(() => app.Quit(0));
        }

        private static void WordToPdf(dynamic app, string input, string output)
        {
            PrepareWord(app);
            dynamic doc = null;
            try
            {
                doc = OpenWord(app, input);
                OfficeTrace.Add("导出 PDF");
                // wdExportFormatPDF = 17；老一些的 WPS 没有 ExportAsFixedFormat，退回“另存为 PDF”（wdFormatPDF = 17）
                try
                {
                    doc.ExportAsFixedFormat(output, 17);
                }
                catch (Exception ex) when (ex is COMException || ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                {
                    OfficeTrace.Error("导出 PDF", ex);
                    doc.SaveAs(output, 17);
                }
            }
            finally
            {
                CloseWord(app, doc);
            }
        }

        private static void ExcelToPdf(dynamic app, string input, string output)
        {
            Try(() => app.Visible = false);
            Try(() => app.DisplayAlerts = false);
            Try(() => app.ScreenUpdating = false);
            Try(() => app.AskToUpdateLinks = false);
            dynamic book = null;
            try
            {
                // Filename, UpdateLinks（0 = 不更新外部链接）, ReadOnly, Format, Password
                OfficeTrace.Add("打开表格");
                book = app.Workbooks.Open(input, 0, true, Type.Missing, NoPassword);
                OfficeTrace.Add("导出 PDF");
                try
                {
                    // xlTypePDF = 0
                    book.ExportAsFixedFormat(0, output);
                }
                catch (COMException ex)
                {
                    throw new PdfToolException("表格没有可打印的内容。", ex);
                }
            }
            finally
            {
                if (book != null)
                {
                    Try(() => book.Close(false));
                    Release(book);
                }
                var others = 0;
                Try(() => others = (int)app.Workbooks.Count);
                if (others == 0)
                    Try(() => app.Quit());
            }
        }

        private static void PowerPointToPdf(dynamic app, string input, string output)
        {
            // PowerPoint 整台电脑只开一个进程：用户正开着 PPT 时，这里拿到的就是那个进程，转完不能退出它
            var before = 0;
            Try(() => before = (int)app.Presentations.Count);
            dynamic deck = null;
            try
            {
                // FileName, ReadOnly（msoTrue = -1）, Untitled（msoFalse = 0）, WithWindow（msoFalse，不显示窗口）
                OfficeTrace.Add("打开演示文稿");
                deck = app.Presentations.Open(input, -1, 0, 0);
                OfficeTrace.Add("另存为 PDF");
                // ppSaveAsPDF = 32
                deck.SaveAs(output, 32);
            }
            finally
            {
                if (deck != null)
                {
                    Try(() => deck.Close());
                    Release(deck);
                }
                var others = before;
                Try(() => others = (int)app.Presentations.Count);
                if (before == 0 && others == 0)
                    Try(() => app.Quit());
            }
        }

        // ================= 后台进程 =================

        /// <summary>
        /// 在 STA 线程里启动 progId 对应的程序并执行 work。超时或取消时，结束本次新开的进程（按进程名对比启动前后），
        /// 不会碰用户原来开着的 Word/Excel。
        /// </summary>
        private static void Run(string progId, string processName, Action<dynamic> work, CancellationToken cancel)
        {
            try
            {
                RunOnce(progId, processName, work, cancel);
            }
            catch (PdfToolException ex) when (IsDisconnect(ex.InnerException))
            {
                // Office 刚启动就退出了（第一次运行的初始化、加载项崩溃等），换一个新进程再试一次
                cancel.ThrowIfCancellationRequested();
                OfficeTrace.Add("连接断开，1.5 秒后重试");
                Thread.Sleep(1500);
                RunOnce(progId, processName, work, cancel);
            }
        }

        /// <summary>和 Office 的连接断了：对象不存在、已断开、RPC 服务器不可用、调用失败。</summary>
        private static bool IsDisconnect(Exception ex)
        {
            if (!(ex is COMException com))
                return false;
            var code = (uint)com.ErrorCode;
            return code == 0x80010114 || code == 0x80010108 || code == 0x800706BA || code == 0x800706BE;
        }

        private static void RunOnce(string progId, string processName, Action<dynamic> work, CancellationToken cancel)
        {
            var before = new HashSet<int>(ProcessIds(processName));
            OfficeTrace.Add("启动 " + progId + "：" + ServerPath(progId));
            OfficeTrace.Processes("启动前", processName);
            Exception error = null;
            var thread = new Thread(() =>
            {
                dynamic app = null;
                try
                {
                    var type = Type.GetTypeFromProgID(progId);
                    if (type == null)
                        throw new PdfToolException("没有找到 " + progId + "。");
                    app = Activator.CreateInstance(type);
                    OfficeTrace.Processes("已创建", processName);
                    Try(() => OfficeTrace.Add("版本 " + (string)app.Version + "，Build " + (string)app.Build));
                    work(app);
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                finally
                {
                    if (app != null)
                        Release(app);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();

            var watch = Stopwatch.StartNew();
            while (!thread.Join(300))
            {
                if (!cancel.IsCancellationRequested && watch.Elapsed < Timeout)
                    continue;
                KillNewProcesses(processName, before);
                thread.Join(TimeSpan.FromSeconds(10));
                cancel.ThrowIfCancellationRequested();
                throw new PdfToolException("超过 " + (int)Timeout.TotalMinutes + " 分钟没完成，已停止。");
            }

            OfficeTrace.Processes("结束后", processName);
            if (error == null)
                return;
            OfficeTrace.Error("COM 调用", error);
            if (error is PdfToolException)
                throw error;
            var name = progId.StartsWith("K", StringComparison.Ordinal) ? "WPS" : progId.Substring(0, progId.IndexOf('.'));
            if (error is COMException com)
            {
                var message = com.Message ?? "";
                if (message.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0 || message.IndexOf("密码", StringComparison.Ordinal) >= 0)
                    throw new PdfToolException("文档有密码，请先去掉密码。", com);
                if ((uint)com.ErrorCode == 0x80080005)
                    throw new PdfToolException(name + " 启动不了，请先手动打开一次 " + name + "。", com);
                if (IsDisconnect(com))
                    throw new PdfToolException(name + " 意外退出，请先手动打开一次 " + name + "，处理完弹出的窗口再试。", com);
                throw new PdfToolException(name + " 转换失败：" + message, com);
            }
            throw new PdfToolException(name + " 转换失败：" + error.Message, error);
        }

        private static IEnumerable<int> ProcessIds(string name)
        {
            var list = new List<int>();
            foreach (var p in Process.GetProcessesByName(name))
            {
                list.Add(p.Id);
                p.Dispose();
            }
            return list;
        }

        private static void KillNewProcesses(string name, HashSet<int> before)
        {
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

        /// <summary>Office 写到同目录的临时文件（扩展名要对，WPS 按扩展名判断格式），成功后改成正式名字。</summary>
        private static void WriteVia(string output, string extension, Action<string> write)
        {
            var folder = Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);
            var temp = Path.Combine(folder ?? "", "~ycbox-" + Guid.NewGuid().ToString("N").Substring(0, 8) + extension);
            try
            {
                write(temp);
                if (!File.Exists(temp))
                    throw new PdfToolException("转换没有生成文件。");
                if (File.Exists(output))
                    File.Delete(output);
                File.Move(temp, output);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new PdfToolException("没有权限写入 " + folder + "，请换个保存位置。", ex);
            }
            finally
            {
                try
                {
                    if (File.Exists(temp))
                        File.Delete(temp);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
        }

        private static void Try(Action action, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        {
            try
            {
                action();
            }
            catch (Exception ex) when (ex is COMException || ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException || ex is InvalidCastException)
            {
                OfficeTrace.Error("第 " + line + " 行（可忽略）", ex);
            }
        }

        /// <summary>progId 对应的程序路径（排查用）。</summary>
        private static string ServerPath(string progId)
        {
            try
            {
                using (var key = Registry.ClassesRoot.OpenSubKey(progId + @"\CLSID"))
                {
                    var clsid = key?.GetValue(null) as string;
                    if (clsid == null)
                        return "没有 CLSID";
                    foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                        using (var root = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, view))
                        using (var server = root.OpenSubKey(@"CLSID\" + clsid + @"\LocalServer32"))
                        {
                            var command = server?.GetValue(null) as string;
                            if (command != null)
                                return clsid + " " + command;
                        }
                    return clsid + " 没有 LocalServer32";
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
            {
                return "读不到：" + ex.Message;
            }
        }

        private static void Release(object com)
        {
            try
            {
                if (com != null && Marshal.IsComObject(com))
                    Marshal.FinalReleaseComObject(com);
            }
            catch (ArgumentException)
            {
            }
        }
    }
}
