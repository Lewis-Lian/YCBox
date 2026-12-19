using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;
using YCBox.Core.Pdf;

namespace YCBox.Core.Tests
{
    /// <summary>办公应用 → PDF 工具：页码范围、起名、合并拆分、图片互转、提取文字（都在本地，不需要 Office）。</summary>
    public class PdfToolsTests
    {
        // ---------- 页码范围 ----------

        [Fact]
        public void ParsesPageRanges()
        {
            Assert.True(PageRanges.TryParse("1-3, 5，8-", 10, out var ranges, out _));
            Assert.Equal(new[] { "1-3", "5", "8-10" }, ranges.Select(r => r.ToString()));
            Assert.Equal("第1-3页", ranges[0].Label);
            Assert.Equal("第5页", ranges[1].Label);
        }

        [Fact]
        public void AcceptsChineseSeparatorsAndClampsEnd()
        {
            Assert.True(PageRanges.TryParse("2～4、6-99", 8, out var ranges, out _));
            Assert.Equal(new[] { "2-4", "6-8" }, ranges.Select(r => r.ToString()));
        }

        [Theory]
        [InlineData("", 5)]
        [InlineData("abc", 5)]
        [InlineData("4-2", 5)]
        [InlineData("7", 5)]
        [InlineData("0", 5)]
        public void RejectsBadRanges(string text, int pages)
        {
            Assert.False(PageRanges.TryParse(text, pages, out _, out var error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void SplitsEveryNPages()
        {
            Assert.Equal(new[] { "1-3", "4-6", "7-9", "10" }, PageRanges.Every(3, 10).Select(r => r.ToString()));
        }

        // ---------- 起名 ----------

        [Fact]
        public void NeverOverwritesExistingFiles()
        {
            using (var dir = new TempDirectory())
            {
                Assert.Equal(Path.Combine(dir.Path, "报告.pdf"), OutputPaths.UniqueFile(dir.Path, "报告", ".pdf"));
                File.WriteAllText(Path.Combine(dir.Path, "报告.pdf"), "");
                Assert.Equal(Path.Combine(dir.Path, "报告 (2).pdf"), OutputPaths.UniqueFile(dir.Path, "报告", "pdf"));
                Assert.Equal("a_b", OutputPaths.SafeName("a/b"));
            }
        }

        // ---------- PDF ----------

        [Fact]
        public void MergesAndSplits()
        {
            using (var dir = new TempDirectory())
            {
                var a = MakePdf(dir.Path, "a.pdf", 2);
                var b = MakePdf(dir.Path, "b.pdf", 3);
                var merged = Path.Combine(dir.Path, "合并.pdf");
                var done = 0;
                PdfTools.Merge(new[] { a, b }, merged, _ => done++);
                Assert.Equal(2, done);
                Assert.Equal(5, PageCount(merged));
                Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));

                Assert.True(PageRanges.TryParse("1-2, 4-", 5, out var ranges, out _));
                var parts = PdfTools.Split(merged, ranges, dir.Path);
                Assert.Equal(new[] { "合并_第1-2页.pdf", "合并_第4-5页.pdf" }, parts.Select(Path.GetFileName));
                Assert.Equal(2, PageCount(parts[0]));
                Assert.Equal(2, PageCount(parts[1]));
            }
        }

        [Fact]
        public void ReportsBrokenPdfInChinese()
        {
            using (var dir = new TempDirectory())
            {
                var bad = Path.Combine(dir.Path, "坏的.pdf");
                File.WriteAllText(bad, "not a pdf");
                var ex = Assert.Throws<PdfToolException>(() => PdfTools.Merge(new[] { bad }, Path.Combine(dir.Path, "out.pdf")));
                Assert.Contains("坏的.pdf", ex.Message);
                Assert.False(File.Exists(Path.Combine(dir.Path, "out.pdf")));
            }
        }

        [Fact]
        public void MergesPdfWithBrokenXrefTable()
        {
            using (var dir = new TempDirectory())
            {
                // 目录表（xref）声明的条数比实际多一条：看图软件照常打开，PDFsharp 会报 “Unexpected token”
                var good = MakePdf(dir.Path, "正常.pdf", 2);
                var broken = MakePdf(dir.Path, "目录坏了.pdf", 3);
                var text = System.Text.Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(broken));
                var at = text.LastIndexOf("\nxref\n0 ", System.StringComparison.Ordinal);
                Assert.True(at >= 0, "PDFsharp 写的是传统目录表");
                var start = at + "\nxref\n0 ".Length;
                var end = text.IndexOf('\n', start);
                var count = int.Parse(text.Substring(start, end - start).Trim());
                text = text.Substring(0, start) + (count + 1) + text.Substring(end);
                File.WriteAllBytes(broken, System.Text.Encoding.GetEncoding(28591).GetBytes(text));

                var output = Path.Combine(dir.Path, "合并.pdf");
                PdfTools.Merge(new[] { good, broken }, output);
                Assert.Equal(5, PageCount(output));
            }
        }

        [Fact]
        public void ImagesBecomePagesAndRotatedPhotosAreUpright()
        {
            using (var dir = new TempDirectory())
            {
                var wide = MakeImage(dir.Path, "横.png", 400, 200, ImageFormat.Png);
                var tall = MakeImage(dir.Path, "竖.jpg", 200, 400, ImageFormat.Jpeg);
                var output = Path.Combine(dir.Path, "图片.pdf");
                PdfTools.ImagesToPdf(new[] { wide, tall }, output, ImagePageSize.A4);
                using (var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import))
                {
                    Assert.Equal(2, doc.PageCount);
                    Assert.True(doc.Pages[0].Width.Point > doc.Pages[0].Height.Point, "横图用横向 A4");
                    Assert.True(doc.Pages[1].Width.Point < doc.Pages[1].Height.Point);
                }

                var same = Path.Combine(dir.Path, "原大小.pdf");
                PdfTools.ImagesToPdf(new[] { wide }, same, ImagePageSize.SameAsImage);
                Assert.Equal(1, PageCount(same));
            }
        }

        [Fact]
        public void RendersPagesAndExtractsText()
        {
            using (var dir = new TempDirectory())
            {
                var pdf = MakePdf(dir.Path, "文字.pdf", 2, "Hello YCBox");
                Assert.Equal(2, PdfTools.CountPages(pdf));

                var images = PdfTools.ToImages(pdf, Path.Combine(dir.Path, "图"), PageImageFormat.Png, 72);
                Assert.Equal(new[] { "第1页.png", "第2页.png" }, images.Select(Path.GetFileName));
                using (var img = Image.FromFile(images[0]))
                {
                    Assert.InRange(img.Width, 590, 600);
                }

                var txt = Path.Combine(dir.Path, "文字.txt");
                var chars = PdfTools.ToText(pdf, txt);
                Assert.True(chars > 0);
                Assert.Contains("Hello YCBox", File.ReadAllText(txt));

                var scanned = Path.Combine(dir.Path, "扫描.pdf");
                PdfTools.ToScanned(pdf, scanned, 72);
                Assert.Equal(2, PageCount(scanned));
                // 扫描型 PDF 里没有文字了
                var txt2 = Path.Combine(dir.Path, "扫描.txt");
                Assert.Equal(0, PdfTools.ToText(scanned, txt2));
            }
        }

        [Fact]
        public void ParsesWordVersion()
        {
            Assert.Equal(16, OfficeConverter.ParseCurVer("Word.Application.16"));
            Assert.Equal(0, OfficeConverter.ParseCurVer(null));
            Assert.Equal(OfficeKind.Excel, OfficeConverter.KindOf(@"C:\a\表.XLSX"));
            Assert.Equal(OfficeKind.Word, OfficeConverter.KindOf("a.wps"));
            Assert.Null(OfficeConverter.KindOf("a.pdf"));
        }

        [Fact]
        public void RecognizesWpsTakingOverOfficeInterfaces()
        {
            Assert.True(OfficeConverter.IsKingsoft(@"C:\Users\a\AppData\Local\Kingsoft\WPS Office\12.1.0\office6\wps.exe"));
            Assert.True(OfficeConverter.IsKingsoft(@"D:\WPS\office6\et.exe"));
            Assert.False(OfficeConverter.IsKingsoft(@"C:\Program Files\Microsoft Office\Root\Office16\WINWORD.EXE"));
            Assert.False(OfficeConverter.IsKingsoft(null));
        }

        [Fact]
        public void ReadsOfficeServerPath()
        {
            Assert.Equal(@"C:\Program Files\Microsoft Office\root\Office16\WINWORD.EXE",
                OfficeConverter.ExePath(@"""C:\Program Files\Microsoft Office\root\Office16\WINWORD.EXE"" /Automation"));
            Assert.Equal(@"C:\PROGRA~1\MICROS~1\Office15\WINWORD.EXE", OfficeConverter.ExePath(@"C:\PROGRA~1\MICROS~1\Office15\WINWORD.EXE /Automation"));
            Assert.Null(OfficeConverter.ExePath(""));
        }

        // ---------- 帮助 ----------

        private static string MakePdf(string folder, string name, int pages, string text = null)
        {
            var path = Path.Combine(folder, name);
            using (var doc = new PdfDocument())
            {
                for (var i = 0; i < pages; i++)
                {
                    var page = doc.AddPage();
                    page.Width = XUnit.FromPoint(595);
                    page.Height = XUnit.FromPoint(842);
                    using (var gfx = XGraphics.FromPdfPage(page))
                    {
                        gfx.DrawRectangle(XBrushes.LightGray, 50, 50, 200, 100);
                        if (text != null)
                            gfx.DrawString(text, new XFont("Arial", 20), XBrushes.Black, 60, 200);
                    }
                }
                doc.Save(path);
            }
            return path;
        }

        private static int PageCount(string path)
        {
            using (var doc = PdfReader.Open(path, PdfDocumentOpenMode.Import))
                return doc.PageCount;
        }

        private static string MakeImage(string folder, string name, int w, int h, ImageFormat format)
        {
            var path = Path.Combine(folder, name);
            using (var bmp = new Bitmap(w, h))
            {
                using (var g = Graphics.FromImage(bmp))
                    g.Clear(Color.SteelBlue);
                bmp.Save(path, format);
            }
            return path;
        }
    }
}
