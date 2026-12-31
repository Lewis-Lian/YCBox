using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace YCBox.Core.Pdf
{
    /// <summary>
    /// 在单独的普通权限进程（YCBox.OfficeWorker.exe）里处理 PDF 和图片。
    /// YCBox 以管理员身份运行，而 PDF 常常来自网上：解析库（PDFium、PDFsharp、GDI+）万一有漏洞，坏文件拿到的只是普通权限；崩溃了也不影响 YCBox。
    /// 做法：建一个临时文件夹，任务写进 job.txt；处理程序把进度写进 progress.txt、结果写进 out；这边边读进度边把结果移到保存位置。
    /// 处理程序说的话都不当真：只收 out 里的普通文件，保存到哪里由这边决定。
    /// </summary>
    public static class PdfWorker
    {
        /// <summary>命令行第一个参数，和 Office 转换区分开。</summary>
        public const string Verb = "pdf";

        private const string JobName = "job.txt";
        private const string ProgressName = "progress.txt";
        private const string AliveName = "alive";
        private const string OutName = "out";

        /// <summary>读页数在后台进行、没有停止按钮，一个文件这么久没结果就放弃。</summary>
        private static readonly TimeSpan CountTimeout = TimeSpan.FromSeconds(60);

        // ================= 给界面用的（和 PdfTools 同名的方法作用相同） =================

        /// <summary>逐个读出页数：counted(第几个, 页数, 失败原因)，成功时失败原因是 null。</summary>
        public static void CountPages(IList<string> inputs, Action<int, int, string> counted, CancellationToken cancel = default(CancellationToken))
        {
            if (!NeedsWorker())
            {
                for (var i = 0; i < inputs.Count; i++)
                    CountOne(inputs[i], i, counted);
                return;
            }
            // 正常只启动一次；某个文件让处理程序崩溃时记下它，从下一个接着读
            var next = 0;
            while (next < inputs.Count)
            {
                var start = next;
                string error;
                try
                {
                    Run("count", "", inputs.Skip(start).ToList(), null, null, cancel, CountTimeout, (i, pages, message) =>
                    {
                        if (start + i != next)
                            return;
                        next++;
                        counted(start + i, pages, message);
                    });
                    error = "无法读取。";
                }
                catch (PdfToolException ex)
                {
                    error = ex.Message;
                }
                if (next < inputs.Count)
                    counted(next++, 0, error);
            }
        }

        /// <summary>一个文件的页数（读不了时抛 PdfToolException）。</summary>
        public static int CountPages(string input, CancellationToken cancel = default(CancellationToken))
        {
            var result = 0;
            string error = null;
            CountPages(new[] { input }, (_, pages, message) =>
            {
                result = pages;
                error = message;
            }, cancel);
            if (error != null)
                throw new PdfToolException(error);
            return result;
        }

        public static void Merge(IList<string> inputs, string output, Action<int> fileDone = null, CancellationToken cancel = default(CancellationToken))
        {
            if (!NeedsWorker())
                PdfTools.Merge(inputs, output, fileDone, cancel);
            else
                RunSingle("merge", "", inputs, output, (done, _) => fileDone?.Invoke(done - 1), cancel);
        }

        public static void ImagesToPdf(IList<string> images, string output, ImagePageSize size, Action<int> imageDone = null,
            CancellationToken cancel = default(CancellationToken))
        {
            if (!NeedsWorker())
                PdfTools.ImagesToPdf(images, output, size, imageDone, cancel);
            else
                RunSingle("topdf", size.ToString(), images, output, (done, _) => imageDone?.Invoke(done - 1), cancel);
        }

        public static List<string> Split(string input, IList<PageRange> ranges, string folder, Action<int> rangeDone = null,
            CancellationToken cancel = default(CancellationToken))
        {
            if (!NeedsWorker())
                return PdfTools.Split(input, ranges, folder, rangeDone, cancel);
            var options = string.Join(",", ranges.Select(r => Text(r.First) + ":" + Text(r.Last)));
            return RunMany("split", options, input, folder, (done, _) => rangeDone?.Invoke(done - 1), cancel);
        }

        public static List<string> ToImages(string input, string folder, PageImageFormat format, int dpi,
            Action<int, int> pageDone = null, CancellationToken cancel = default(CancellationToken))
        {
            return NeedsWorker()
                ? RunMany("images", format + "," + Text(dpi), input, folder, pageDone, cancel)
                : PdfTools.ToImages(input, folder, format, dpi, pageDone, cancel);
        }

        public static int ToText(string input, string output, Action<int, int> pageDone = null, CancellationToken cancel = default(CancellationToken))
        {
            return NeedsWorker()
                ? Number(RunSingle("text", "", new[] { input }, output, pageDone, cancel))
                : PdfTools.ToText(input, output, pageDone, cancel);
        }

        public static void ToScanned(string input, string output, int dpi, Action<int, int> pageDone = null,
            CancellationToken cancel = default(CancellationToken))
        {
            if (!NeedsWorker())
                PdfTools.ToScanned(input, output, dpi, pageDone, cancel);
            else
                RunSingle("scanned", Text(dpi), new[] { input }, output, pageDone, cancel);
        }

        /// <summary>测试用：处理程序自己是不是管理员身份。</summary>
        internal static bool WorkerIsElevated() =>
            Run("whoami", "", new string[0], null, null, CancellationToken.None, CountTimeout, null) != "0";

        /// <summary>自己就是普通权限时没必要再开一个进程。</summary>
        private static bool NeedsWorker() => UnelevatedProcess.CurrentIsElevated();

        // ================= YCBox 这边 =================

        private static string RunSingle(string mode, string options, IList<string> inputs, string output, Action<int, int> progress, CancellationToken cancel)
        {
            var saved = false;
            var value = Run(mode, options, inputs, _ =>
            {
                saved = true;
                return output;
            }, progress, cancel, null, null);
            if (!saved)
                throw new PdfToolException("处理没有完成，请重试。");
            return value;
        }

        private static List<string> RunMany(string mode, string options, string input, string folder, Action<int, int> progress, CancellationToken cancel)
        {
            var outputs = new List<string>();
            Run(mode, options, new[] { input }, name =>
            {
                var path = OutputPaths.UniqueFile(folder, Path.GetFileNameWithoutExtension(name), Path.GetExtension(name));
                outputs.Add(path);
                return path;
            }, progress, cancel, null, null);
            return outputs;
        }

        /// <summary>
        /// 做一个任务，返回处理程序给的结果值。处理程序（普通权限）打不开的输入文件，由这边复制一份给它再做一次。
        /// </summary>
        private static string Run(string mode, string options, IList<string> inputs, Func<string, string> target, Action<int, int> progress,
            CancellationToken cancel, TimeSpan? idleLimit, Action<int, int, string> counted)
        {
            var denied = new List<int>();
            var value = RunOnce(mode, options, inputs, denied, target, progress, cancel, idleLimit, counted);
            if (denied.Count == 0)
                return value;
            var copies = denied.ToList();
            denied.Clear();
            value = RunOnce(mode, options, inputs, denied, target, progress, cancel, idleLimit, counted, copies);
            if (denied.Count > 0)
                throw new PdfToolException("无法读取 " + Path.GetFileName(inputs[denied[0]]) + "。");
            return value;
        }

        private static string RunOnce(string mode, string options, IList<string> inputs, List<int> denied, Func<string, string> target,
            Action<int, int> progress, CancellationToken cancel, TimeSpan? idleLimit, Action<int, int, string> counted, List<int> copies = null)
        {
            cancel.ThrowIfCancellationRequested();
            var exe = PdfTools.ProgramFolders().Select(d => Path.Combine(d, OfficeWorker.ExeName)).FirstOrDefault(File.Exists);
            if (exe == null)
                throw new PdfToolException("找不到 " + OfficeWorker.ExeName + "，请重新下载 YCBox。");

            var work = Path.Combine(Path.GetTempPath(), "YCBox-pdf-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var outDir = Path.Combine(work, OutName);
            try
            {
                Directory.CreateDirectory(work, UserOnly());
                Directory.CreateDirectory(outDir);
                var paths = inputs.ToList();
                foreach (var i in copies ?? new List<int>())
                    paths[i] = CopyInput(inputs[i], Path.Combine(work, "in" + Text(i)));
                File.WriteAllLines(Path.Combine(work, JobName), new[] { mode, options }.Concat(paths), new UTF8Encoding(false));

                // 一直占着这个文件：YCBox 意外退出时系统会放开它，处理程序发现后自己结束
                using (new FileStream(Path.Combine(work, AliveName), FileMode.Create, FileAccess.Write, FileShare.None))
                using (var worker = StartWorker(exe, work))
                {
                    var exited = false;
                    try
                    {
                        var file = Path.Combine(work, ProgressName);
                        long offset = 0;
                        var current = 0;
                        string value = null, error = null;
                        var finished = false;
                        var quiet = Stopwatch.StartNew();
                        while (!exited)
                        {
                            exited = worker.WaitForExit(100);
                            cancel.ThrowIfCancellationRequested();
                            foreach (var line in NewLines(file, ref offset))
                            {
                                quiet.Restart();
                                var parts = line.Split(new[] { '\t' }, 4);
                                switch (parts[0])
                                {
                                    case "progress" when parts.Length > 2:
                                        var done = Number(parts[1]);
                                        if (done < 1 || done > Number(parts[2]))
                                            break;
                                        current = done;
                                        progress?.Invoke(done, Number(parts[2]));
                                        break;
                                    case "file" when parts.Length > 1 && target != null:
                                        Collect(outDir, parts[1], target);
                                        break;
                                    case "count" when parts.Length > 3:
                                        counted?.Invoke(Number(parts[1]), Number(parts[2]), parts[3].Length == 0 ? null : parts[3]);
                                        break;
                                    case "denied" when parts.Length > 1:
                                        var index = Number(parts[1]);
                                        if (index >= 0 && index < inputs.Count)
                                            denied.Add(index);
                                        break;
                                    case "ok":
                                        finished = true;
                                        value = parts.Length > 1 ? parts[1] : "";
                                        break;
                                    case "error":
                                        error = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : "处理失败。";
                                        break;
                                }
                            }
                            if (!exited && idleLimit != null && quiet.Elapsed > idleLimit.Value)
                                throw new PdfToolException("太久没有响应，已停止。");
                        }
                        if (error != null)
                            throw new PdfToolException(error);
                        if (!finished && denied.Count == 0)
                        {
                            // 没说成功也没说失败就退出了：解析库崩溃。合成时 current 正好是还没做完的那个文件
                            var culprit = inputs.Count == 0 ? "" : Path.GetFileName(inputs[inputs.Count == 1 ? 0 : Math.Min(current, inputs.Count - 1)]) + " ";
                            throw new PdfToolException(culprit + "处理时意外中断，文件可能已损坏。");
                        }
                        return value;
                    }
                    finally
                    {
                        if (!exited)
                        {
                            worker.Kill();
                            worker.WaitForExit(5000);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw new PdfToolException("处理失败：" + ex.Message, ex);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(work))
                        Directory.Delete(work, true);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
        }

        private static UnelevatedProcess StartWorker(string exe, string work)
        {
            try
            {
                return UnelevatedProcess.StartRestricted(exe, Verb + " \"" + work + "\"");
            }
            catch (Win32Exception ex)
            {
                // 不退回到在本进程（管理员）里做：那样就失去了隔离的意义
                throw new PdfToolException("PDF 处理程序启动失败（错误 " + ex.NativeErrorCode + "），请检查是否被杀毒软件拦截。", ex);
            }
        }

        /// <summary>临时文件夹只给当前用户、管理员和系统。明确写上用户本人：去掉管理员权限的处理程序只能靠这一条访问。</summary>
        private static DirectorySecurity UserOnly()
        {
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            using (var me = WindowsIdentity.GetCurrent())
            {
                foreach (var sid in new[]
                {
                    me.User,
                    new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                })
                    security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            }
            return security;
        }

        /// <summary>复制到单独的文件夹，保留原来的名字（失败原因里要显示）。</summary>
        private static string CopyInput(string input, string folder)
        {
            Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, OutputPaths.SafeName(Path.GetFileNameWithoutExtension(input)) + Path.GetExtension(input));
            // 自己读写而不用 File.Copy：不带过去只读属性和“来自网络”标记
            using (var from = File.OpenRead(input))
            using (var to = File.Create(copy))
                from.CopyTo(to);
            return copy;
        }

        /// <summary>把 out 里的一个结果移到保存位置。</summary>
        private static void Collect(string outDir, string name, Func<string, string> target)
        {
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name == "." || name == "..")
                throw new PdfToolException("处理结果不对，已停止。");
            var file = Path.Combine(outDir, name);
            // 只收普通文件：不跟着链接走，免得把别处的文件当成结果
            if ((File.GetAttributes(outDir) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(file) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new PdfToolException("处理结果不对，已停止。");
            PdfTools.WriteSafely(target(name), temp => File.Move(file, temp));
        }

        /// <summary>读出新写完的整行，没写完的半行留到下次。</summary>
        private static List<string> NewLines(string file, ref long offset)
        {
            var lines = new List<string>();
            if (!File.Exists(file))
                return lines;
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var buffer = new MemoryStream())
            {
                stream.Position = offset;
                stream.CopyTo(buffer);
                var bytes = buffer.ToArray();
                var end = Array.LastIndexOf(bytes, (byte)'\n');
                if (end < 0)
                    return lines;
                offset += end + 1;
                lines.AddRange(Encoding.UTF8.GetString(bytes, 0, end).Split('\n'));
                return lines;
            }
        }

        // ================= 处理程序那边 =================

        /// <summary>处理程序的入口：参数是 pdf 和临时文件夹。</summary>
        public static int RunJob(string[] args)
        {
            if (args.Length != 2 || args[0] != Verb)
                return 2;
            // 解析库崩溃时直接退出，不弹“已停止工作”的窗口（弹了就会一直等用户点）
            NativeMethods.SetErrorMode(0x0001 | 0x0002);
            var work = args[1];
            ExitWithParent(Path.Combine(work, AliveName));

            var job = File.ReadAllLines(Path.Combine(work, JobName), Encoding.UTF8);
            string mode = job[0], options = job[1];
            var inputs = job.Skip(2).ToList();
            using (var stream = new FileStream(Path.Combine(work, ProgressName), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" })
            {
                void Say(params string[] parts) => writer.WriteLine(string.Join("\t",
                    parts.Select(p => (p ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '))));
                try
                {
                    var denied = Enumerable.Range(0, inputs.Count).Where(i => !CanRead(inputs[i])).ToList();
                    foreach (var i in denied)
                        Say("denied", Text(i));
                    if (denied.Count > 0)
                        return 1;
                    Say("ok", Do(mode, options, inputs, Path.Combine(work, OutName), Say));
                    return 0;
                }
                catch (PdfToolException ex)
                {
                    Say("error", ex.Message);
                }
                catch (Exception ex)
                {
                    Say("error", "失败：" + ex.Message);
                }
                return 1;
            }
        }

        private delegate void Report(params string[] parts);

        private static string Do(string mode, string options, List<string> inputs, string outDir, Report say)
        {
            void Pages(int done, int total) => say("progress", Text(done), Text(total));
            void Files(int index) => Pages(index + 1, inputs.Count);
            void Saved(string path) => say("file", Path.GetFileName(path));

            switch (mode)
            {
                case "whoami":
                    return UnelevatedProcess.CurrentIsElevated() ? "1" : "0";
                case "count":
                    for (var i = 0; i < inputs.Count; i++)
                        CountOne(inputs[i], i, (index, pages, error) => say("count", Text(index), Text(pages), error));
                    return "";
                case "merge":
                {
                    var output = Path.Combine(outDir, "result.pdf");
                    PdfTools.Merge(inputs, output, Files);
                    Saved(output);
                    return "";
                }
                case "topdf":
                {
                    var output = Path.Combine(outDir, "result.pdf");
                    PdfTools.ImagesToPdf(inputs, output, (ImagePageSize)Enum.Parse(typeof(ImagePageSize), options), Files);
                    Saved(output);
                    return "";
                }
                case "split":
                {
                    var ranges = options.Split(',').Select(r => r.Split(':')).Select(r => new PageRange(Number(r[0]), Number(r[1]))).ToList();
                    PdfTools.Split(inputs[0], ranges, outDir, r => Pages(r + 1, ranges.Count), default(CancellationToken), Saved);
                    return "";
                }
                case "images":
                {
                    var parts = options.Split(',');
                    PdfTools.ToImages(inputs[0], outDir, (PageImageFormat)Enum.Parse(typeof(PageImageFormat), parts[0]), Number(parts[1]), Pages,
                        default(CancellationToken), Saved);
                    return "";
                }
                case "text":
                {
                    var output = Path.Combine(outDir, "result.txt");
                    var chars = PdfTools.ToText(inputs[0], output, Pages);
                    Saved(output);
                    return Text(chars);
                }
                case "scanned":
                {
                    var output = Path.Combine(outDir, "result.pdf");
                    PdfTools.ToScanned(inputs[0], output, Number(options), Pages);
                    Saved(output);
                    return "";
                }
                default:
                    throw new PdfToolException("不支持的功能。");
            }
        }

        private static void CountOne(string input, int index, Action<int, int, string> counted)
        {
            var pages = 0;
            string error = null;
            try
            {
                pages = PdfTools.CountPages(input);
            }
            catch (PdfToolException ex)
            {
                error = ex.Message;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                error = "读不了 " + Path.GetFileName(input) + "：" + ex.Message;
            }
            counted(index, pages, error);
        }

        /// <summary>没有权限，或者以这个身份看不到（YCBox 那边已经确认过文件在）时返回 false。被别的程序占用不算，留给后面报具体原因。</summary>
        private static bool CanRead(string path)
        {
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is FileNotFoundException || ex is DirectoryNotFoundException)
            {
                return false;
            }
            catch (IOException)
            {
                return true;
            }
        }

        /// <summary>YCBox 已经退出（能打开它占着的文件，或者临时文件夹没了）时跟着结束。</summary>
        private static void ExitWithParent(string alive)
        {
            new Thread(() =>
            {
                while (true)
                {
                    Thread.Sleep(2000);
                    try
                    {
                        using (new FileStream(alive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        {
                        }
                    }
                    catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException)
                    {
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        // 还占着，YCBox 还在
                        continue;
                    }
                    Process.GetCurrentProcess().Kill();
                }
            }) { IsBackground = true }.Start();
        }

        private static string Text(int n) => n.ToString(CultureInfo.InvariantCulture);

        private static int Number(string s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;

        private static class NativeMethods
        {
            [DllImport("kernel32.dll")]
            public static extern uint SetErrorMode(uint mode);
        }
    }
}
