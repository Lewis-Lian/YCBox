using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using PdfSharp.Drawing;
using YCBox.Core.Imaging;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Pdfium = PdfiumViewer;

namespace YCBox.Core.Pdf
{
    /// <summary>转换失败的原因，Message 是给用户看的中文。</summary>
    public sealed class PdfToolException : Exception
    {
        public PdfToolException(string message, Exception inner = null) : base(message, inner)
        {
        }
    }

    /// <summary>PDF 转图片的格式。</summary>
    public enum PageImageFormat
    {
        Png,
        Jpeg,
    }

    /// <summary>图片转 PDF 时每页多大。</summary>
    public enum ImagePageSize
    {
        /// <summary>A4，横图自动用横向，图片居中、留一点白边。</summary>
        A4,
        /// <summary>页面和图片一样大（按图片自带的分辨率换算）。</summary>
        SameAsImage,
    }

    /// <summary>
    /// 本地 PDF 处理，不联网、不上传文件。
    /// 写 PDF（合并、拆分、图片转 PDF、转扫描型）用 PDFsharp（MIT）；
    /// 读页面画面和文字（PDF 转图片、提取文字、转扫描型）用 PdfiumViewer（Apache 2.0）带的 Google PDFium。
    /// 输出文件先写到同目录的临时文件，成功后再改名，失败不留半截文件。
    /// 界面不直接调用这里，而是通过 <see cref="PdfWorker"/> 在普通权限的进程里做。
    /// </summary>
    public static class PdfTools
    {
        /// <summary>图片转 PDF 能用的格式（.NET 自带的 GDI+ 能读的）。</summary>
        public static readonly string[] ImageExtensions = ImageFiles.ReadableExtensions;

        /// <summary>页数（读不了时抛 PdfToolException）。</summary>
        public static int CountPages(string path)
        {
            using (var doc = OpenRender(path))
                return doc.PageCount;
        }

        // ================= 合并 / 拆分 =================

        /// <summary>按顺序把几个 PDF 合成一个。fileDone(i) 在第 i 个文件合并完后调用。</summary>
        public static void Merge(IList<string> inputs, string output, Action<int> fileDone = null, CancellationToken cancel = default(CancellationToken))
        {
            if (inputs == null || inputs.Count == 0)
                throw new PdfToolException("还没有选文件。");
            // 原文件要一直开着，到新文件保存完再关
            var sources = new List<PdfDocument>();
            try
            {
                WriteSafely(output, temp =>
                {
                    using (var target = new PdfDocument())
                    {
                        for (var i = 0; i < inputs.Count; i++)
                        {
                            cancel.ThrowIfCancellationRequested();
                            var source = OpenImport(inputs[i]);
                            sources.Add(source);
                            foreach (var page in source.Pages.Cast<PdfPage>())
                                target.AddPage(page);
                            fileDone?.Invoke(i);
                        }
                        target.Save(temp);
                    }
                });
            }
            finally
            {
                foreach (var source in sources)
                    source.Dispose();
            }
        }

        /// <summary>按页码范围拆分，每个范围一个文件，放在 folder 里，文件名是“原名_第1-3页.pdf”。返回生成的文件。每存好一个调用一次 saved(路径)。</summary>
        public static List<string> Split(string input, IList<PageRange> ranges, string folder, Action<int> rangeDone = null,
            CancellationToken cancel = default(CancellationToken), Action<string> saved = null)
        {
            var outputs = new List<string>();
            var name = Path.GetFileNameWithoutExtension(input);
            using (var source = OpenImport(input))
            {
                for (var r = 0; r < ranges.Count; r++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var range = ranges[r];
                    if (range.First < 1 || range.Last > source.PageCount)
                        throw new PdfToolException("页码超出范围：这个文件只有 " + source.PageCount + " 页。");
                    var output = OutputPaths.UniqueFile(folder, name + "_" + range.Label, ".pdf");
                    WriteSafely(output, temp =>
                    {
                        using (var target = new PdfDocument())
                        {
                            for (var p = range.First; p <= range.Last; p++)
                                target.AddPage(source.Pages[p - 1]);
                            target.Save(temp);
                        }
                    });
                    outputs.Add(output);
                    saved?.Invoke(output);
                    rangeDone?.Invoke(r);
                }
            }
            return outputs;
        }

        // ================= 图片转 PDF =================

        /// <summary>几张图片按顺序合成一个 PDF，每张一页。手机照片按拍摄方向转正。</summary>
        public static void ImagesToPdf(IList<string> images, string output, ImagePageSize size, Action<int> imageDone = null,
            CancellationToken cancel = default(CancellationToken))
        {
            if (images == null || images.Count == 0)
                throw new PdfToolException("还没有选图片。");
            WriteSafely(output, temp =>
            {
                using (var doc = new PdfDocument())
                {
                    for (var i = 0; i < images.Count; i++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        AddImagePage(doc, images[i], size);
                        imageDone?.Invoke(i);
                    }
                    doc.Save(temp);
                }
            });
        }

        private static void AddImagePage(PdfDocument doc, string imagePath, ImagePageSize size)
        {
            using (var stream = LoadUprightImage(imagePath))
            using (var image = XImage.FromStream(stream))
            {
                var page = doc.AddPage();
                double imageW = image.PointWidth, imageH = image.PointHeight;
                if (imageW <= 0 || imageH <= 0)
                    throw new PdfToolException(Path.GetFileName(imagePath) + " 不是有效的图片。");

                if (size == ImagePageSize.SameAsImage)
                {
                    // 分辨率不合常理（手机照片常写 72，扫描件可能没写）时按 150 dpi 算，免得页面大得离谱或小得看不清
                    var dpi = image.HorizontalResolution;
                    if (dpi < 72 || dpi > 1200)
                    {
                        imageW = image.PixelWidth * 72.0 / 150;
                        imageH = image.PixelHeight * 72.0 / 150;
                    }
                    page.Width = XUnit.FromPoint(imageW);
                    page.Height = XUnit.FromPoint(imageH);
                    using (var gfx = XGraphics.FromPdfPage(page))
                        gfx.DrawImage(image, 0, 0, imageW, imageH);
                    return;
                }

                // A4：595×842 点，横图用横向；四周留 18 点（约 6 毫米）白边，图片等比缩放后居中，小图不放大
                var landscape = image.PixelWidth > image.PixelHeight;
                double pageW = landscape ? 842 : 595, pageH = landscape ? 595 : 842;
                page.Width = XUnit.FromPoint(pageW);
                page.Height = XUnit.FromPoint(pageH);
                const double margin = 18;
                var scale = Math.Min(1.0, Math.Min((pageW - 2 * margin) / imageW, (pageH - 2 * margin) / imageH));
                var w = imageW * scale;
                var h = imageH * scale;
                using (var gfx = XGraphics.FromPdfPage(page))
                    gfx.DrawImage(image, (pageW - w) / 2, (pageH - h) / 2, w, h);
            }
        }

        /// <summary>
        /// 读图片。手机照片的像素常常是横着存的，靠 EXIF“方向”标记告诉看图软件转一下；PDF 不认这个标记，所以先转正。
        /// 没有方向标记的原样交给 PDFsharp（JPEG 不重新压缩）。
        /// </summary>
        internal static Stream LoadUprightImage(string path)
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw new PdfToolException("读不了 " + Path.GetFileName(path) + "：" + ex.Message, ex);
            }

            try
            {
                using (var probe = new MemoryStream(bytes))
                using (var img = Image.FromStream(probe, false, false))
                {
                    var flip = ImageFiles.ExifFlip(img);
                    if (flip == RotateFlipType.RotateNoneFlipNone)
                        return new MemoryStream(bytes);
                    using (var bmp = new Bitmap(img))
                    {
                        bmp.RotateFlip(flip);
                        var outStream = new MemoryStream();
                        if (img.RawFormat.Equals(ImageFormat.Jpeg))
                            ImageFiles.SaveJpeg(bmp, outStream, 92);
                        else
                            bmp.Save(outStream, ImageFormat.Png);
                        outStream.Position = 0;
                        return outStream;
                    }
                }
            }
            catch (ArgumentException ex)
            {
                throw new PdfToolException(Path.GetFileName(path) + " 不是支持的图片格式。", ex);
            }
            catch (OutOfMemoryException ex)
            {
                // GDI+ 读到损坏或不支持的图片时报的就是“内存不足”
                throw new PdfToolException(Path.GetFileName(path) + " 无法打开，文件可能已损坏。", ex);
            }
        }

        // ================= PDF 转图片 / 文字 / 扫描型 =================

        /// <summary>每页一张图片，放进 folder（会新建）。返回生成的图片。pageDone(已完成页数, 总页数)；每存好一张调用一次 saved(路径)。</summary>
        public static List<string> ToImages(string input, string folder, PageImageFormat format, int dpi,
            Action<int, int> pageDone = null, CancellationToken cancel = default(CancellationToken), Action<string> saved = null)
        {
            var outputs = new List<string>();
            var ext = format == PageImageFormat.Jpeg ? ".jpg" : ".png";
            using (var doc = OpenRender(input))
            {
                Directory.CreateDirectory(folder);
                var digits = doc.PageCount.ToString().Length;
                for (var i = 0; i < doc.PageCount; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var output = OutputPaths.UniqueFile(folder, "第" + (i + 1).ToString().PadLeft(digits, '0') + "页", ext);
                    using (var bmp = RenderPage(doc, i, dpi))
                    {
                        WriteSafely(output, temp =>
                        {
                            using (var fs = File.Create(temp))
                            {
                                if (format == PageImageFormat.Jpeg)
                                    ImageFiles.SaveJpeg(bmp, fs, 90);
                                else
                                    bmp.Save(fs, ImageFormat.Png);
                            }
                        });
                    }
                    outputs.Add(output);
                    saved?.Invoke(output);
                    pageDone?.Invoke(i + 1, doc.PageCount);
                }
            }
            return outputs;
        }

        /// <summary>把每页的文字提取成一个 txt（UTF-8 带 BOM，Win7 的记事本也能正确显示中文）。返回提取到的字数。</summary>
        public static int ToText(string input, string output, Action<int, int> pageDone = null, CancellationToken cancel = default(CancellationToken))
        {
            var text = new StringBuilder();
            var chars = 0;
            using (var doc = OpenRender(input))
            {
                for (var i = 0; i < doc.PageCount; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    var page = (doc.GetPdfText(i) ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n").TrimEnd();
                    chars += page.Count(c => !char.IsWhiteSpace(c));
                    if (doc.PageCount > 1)
                        text.Append("—— 第 ").Append(i + 1).Append(" 页 ——\r\n");
                    text.Append(page).Append("\r\n\r\n");
                    pageDone?.Invoke(i + 1, doc.PageCount);
                }
            }
            WriteSafely(output, temp => File.WriteAllText(temp, text.ToString(), new UTF8Encoding(true)));
            return chars;
        }

        /// <summary>
        /// 转成扫描型 PDF：每页渲染成图片再装回 PDF，文字不能再被选中、复制或修改（发给别人只看不改时用）。
        /// 页面大小和原文件一样。
        /// </summary>
        public static void ToScanned(string input, string output, int dpi, Action<int, int> pageDone = null,
            CancellationToken cancel = default(CancellationToken))
        {
            using (var source = OpenRender(input))
            {
                WriteSafely(output, temp =>
                {
                    using (var target = new PdfDocument())
                    {
                        for (var i = 0; i < source.PageCount; i++)
                        {
                            cancel.ThrowIfCancellationRequested();
                            var size = source.PageSizes[i];
                            using (var bmp = RenderPage(source, i, dpi))
                            using (var jpeg = new MemoryStream())
                            {
                                ImageFiles.SaveJpeg(bmp, jpeg, 85);
                                jpeg.Position = 0;
                                using (var image = XImage.FromStream(jpeg))
                                {
                                    var page = target.AddPage();
                                    page.Width = XUnit.FromPoint(size.Width);
                                    page.Height = XUnit.FromPoint(size.Height);
                                    using (var gfx = XGraphics.FromPdfPage(page))
                                        gfx.DrawImage(image, 0, 0, size.Width, size.Height);
                                }
                            }
                            pageDone?.Invoke(i + 1, source.PageCount);
                        }
                        target.Save(temp);
                    }
                });
            }
        }

        /// <summary>按 dpi 渲染一页（白底）。特别大的页面（海报、图纸）把长边限制在 12000 像素以内，免得内存不够。</summary>
        private static Bitmap RenderPage(Pdfium.PdfDocument doc, int index, int dpi)
        {
            var size = doc.PageSizes[index];
            double scale = dpi / 72.0;
            var longest = Math.Max(size.Width, size.Height) * scale;
            if (longest > 12000)
                scale *= 12000 / longest;
            var w = Math.Max(1, (int)Math.Round(size.Width * scale));
            var h = Math.Max(1, (int)Math.Round(size.Height * scale));
            var effectiveDpi = (float)(scale * 72);
            try
            {
                var image = doc.Render(index, w, h, effectiveDpi, effectiveDpi, Pdfium.PdfRenderFlags.Annotations);
                var bmp = image as Bitmap ?? new Bitmap(image);
                if (!ReferenceEquals(bmp, image))
                    image.Dispose();
                bmp.SetResolution(effectiveDpi, effectiveDpi);
                return bmp;
            }
            catch (Exception ex) when (ex is OutOfMemoryException || ex is ArgumentException || ex is Pdfium.PdfException)
            {
                throw new PdfToolException("第 " + (index + 1) + " 页无法渲染，请降低清晰度后重试。", ex);
            }
        }

        // ================= 打开文件 =================

        /// <summary>用 PDFsharp 打开（取页面去拼新文件）。</summary>
        private static PdfDocument OpenImport(string path)
        {
            CheckExists(path);
            try
            {
                return PdfReader.Open(path, PdfDocumentOpenMode.Import);
            }
            catch (Exception ex) when (!(ex is PdfToolException) && !(ex is OperationCanceledException))
            {
                // PDFsharp 很严格：目录表（xref）不规范、设了权限密码的文件它都打不开，而看图软件能正常打开。
                // 交给 PDFium 读（它会自己修复目录），去掉权限限制后重新存一份规范的，再给 PDFsharp。
                var repaired = PdfiumRepair.Rewrite(path);
                try
                {
                    return PdfReader.Open(new MemoryStream(repaired), PdfDocumentOpenMode.Import);
                }
                catch (Exception again) when (!(again is OperationCanceledException))
                {
                    throw new PdfToolException(Path.GetFileName(path) + " 无法读取。", again);
                }
            }
        }

        private static readonly object PdfiumLoadLock = new object();
        private static bool _pdfiumLoaded;

        /// <summary>
        /// 自己先把 x64\pdfium.dll 或 x86\pdfium.dll 载入进程。
        /// PdfiumViewer 找不到 pdfium.dll 时会在终结器里抛异常，整个程序直接崩溃；所以找不到就在这里报错，根本不碰 PdfiumViewer。
        /// 载入以后 PdfiumViewer 的 DllImport("pdfium.dll") 会直接用这个已经载入的模块。
        /// </summary>
        internal static void EnsurePdfium()
        {
            lock (PdfiumLoadLock)
            {
                if (_pdfiumLoaded)
                    return;
                var arch = IntPtr.Size == 8 ? "x64" : "x86";
                foreach (var dir in ProgramFolders())
                {
                    var file = Path.Combine(dir, arch, "pdfium.dll");
                    if (File.Exists(file) && NativeMethods.LoadLibrary(file) != IntPtr.Zero)
                    {
                        _pdfiumLoaded = true;
                        return;
                    }
                }
                throw new PdfToolException("找不到 " + arch + "\\pdfium.dll，请重新下载 YCBox。");
            }
        }

        /// <summary>YCBox 的程序文件夹：pdfium.dll、处理程序都在这里。</summary>
        internal static IEnumerable<string> ProgramFolders()
        {
            yield return AppDomain.CurrentDomain.BaseDirectory;
            // 单元测试的运行器可能把程序集复制到临时目录（影子复制），CodeBase 还是原来的位置
            string codeBase = null;
            try
            {
                codeBase = Path.GetDirectoryName(new Uri(typeof(PdfTools).Assembly.CodeBase).LocalPath);
            }
            catch (Exception ex) when (ex is UriFormatException || ex is ArgumentException || ex is NotSupportedException)
            {
            }
            if (codeBase != null)
                yield return codeBase;
        }

        private static class NativeMethods
        {
            [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
            public static extern IntPtr LoadLibrary(string path);
        }

        /// <summary>用 PDFium 打开（画页面、取文字）。</summary>
        internal static Pdfium.PdfDocument OpenRender(string path)
        {
            CheckExists(path);
            EnsurePdfium();
            try
            {
                return Pdfium.PdfDocument.Load(path);
            }
            catch (Pdfium.PdfException ex)
            {
                if (ex.Error == Pdfium.PdfError.PasswordProtected)
                    throw new PdfToolException(Path.GetFileName(path) + " 有打开密码，请先去掉密码。", ex);
                throw new PdfToolException(Path.GetFileName(path) + " 无法读取，文件可能已损坏。", ex);
            }
            catch (DllNotFoundException ex)
            {
                throw new PdfToolException("缺少 pdfium.dll，请重新下载 YCBox。", ex);
            }
            catch (BadImageFormatException ex)
            {
                throw new PdfToolException("pdfium.dll 和系统位数不符，请重新下载 YCBox。", ex);
            }
        }

        private static void CheckExists(string path)
        {
            if (!File.Exists(path))
                throw new PdfToolException("找不到文件：" + path);
        }

        /// <summary>先写到旁边的临时文件，成功后改成正式名字；失败或取消时删掉临时文件。</summary>
        internal static void WriteSafely(string output, Action<string> write)
        {
            var folder = Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);
            var temp = Path.Combine(folder ?? "", "~ycbox-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
            try
            {
                write(temp);
                if (File.Exists(output))
                    File.Delete(output);
                File.Move(temp, output);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new PdfToolException("没有权限写入 " + folder + "，请换个保存位置。", ex);
            }
            catch (IOException ex) when (!(ex is FileNotFoundException))
            {
                throw new PdfToolException("保存失败：" + ex.Message, ex);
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
    }
}
