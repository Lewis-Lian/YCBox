using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using Xunit;
using YCBox.Core.Files;
using YCBox.Core.Imaging;
using YCBox.Core.Ocr;
using YCBox.Core.Qr;

namespace YCBox.Core.Tests
{
    /// <summary>我的应用：图片压缩、批量重命名、二维码、图片转文字的拼字。</summary>
    public class OfficeAppsTests
    {
        // ---------- 图片压缩 ----------

        private static string MakePhoto(string folder, string name, int w, int h)
        {
            var path = Path.Combine(folder, name);
            using (var bmp = new Bitmap(w, h))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    // 有细节的图，压缩才有差别
                    var rnd = new Random(1);
                    for (var i = 0; i < 400; i++)
                        using (var b = new SolidBrush(Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256))))
                            g.FillEllipse(b, rnd.Next(w), rnd.Next(h), rnd.Next(10, 80), rnd.Next(10, 80));
                }
                ImageFiles.SaveJpeg(bmp, path, 100);
            }
            return path;
        }

        [Fact]
        public void ShrinksAndResizesWithoutTouchingOriginal()
        {
            using (var dir = new TempDirectory())
            {
                var photo = MakePhoto(dir.Path, "照片.jpg", 1200, 900);
                var before = File.ReadAllBytes(photo);
                var r = ImageCompressor.Process(photo, dir.Path, new ImageCompressOptions
                {
                    Quality = 60, Resize = ImageResizeMode.MaxSide, MaxSide = 600,
                });
                Assert.Equal("照片_压缩.jpg", Path.GetFileName(r.Output));
                Assert.Equal(600, r.Width);
                Assert.Equal(450, r.Height);
                Assert.True(r.OutputBytes < r.OriginalBytes);
                Assert.Equal(before, File.ReadAllBytes(photo));
            }
        }

        [Fact]
        public void FitsUnderSizeLimit()
        {
            using (var dir = new TempDirectory())
            {
                var photo = MakePhoto(dir.Path, "报名照.jpg", 1600, 1200);
                var r = ImageCompressor.Process(photo, dir.Path, new ImageCompressOptions { Format = ImageOutputFormat.Jpeg, Quality = 95, MaxKb = 30 });
                Assert.False(r.OverLimit);
                Assert.True(new FileInfo(r.Output).Length <= 30 * 1024);
            }
        }

        [Fact]
        public void ConvertsFormat()
        {
            using (var dir = new TempDirectory())
            {
                var photo = MakePhoto(dir.Path, "a.jpg", 100, 80);
                var r = ImageCompressor.Process(photo, dir.Path, new ImageCompressOptions { Format = ImageOutputFormat.Png, Suffix = "" });
                Assert.Equal("a.png", Path.GetFileName(r.Output));
                using (var img = Image.FromFile(r.Output))
                    Assert.Equal(ImageFormat.Png.Guid, img.RawFormat.Guid);
            }
        }

        // ---------- 批量重命名 ----------

        private static List<RenameEntry> Files(TempDirectory dir, params string[] names) =>
            names.Select(n => new RenameEntry(dir.CreateFile(n), new DateTime(2026, 12, 18, 14, 30, 5))).ToList();

        [Fact]
        public void NumbersFilesInListOrder()
        {
            using (var dir = new TempDirectory())
            {
                var entries = Files(dir, "IMG_3.jpg", "IMG_1.jpg", "IMG_2.png");
                BatchRename.Plan(entries, new RenameRule { Mode = RenameMode.Number, BaseName = "旅行_", Start = 1, Digits = 2 });
                Assert.Equal(new[] { "旅行_01.jpg", "旅行_02.jpg", "旅行_03.png" }, entries.Select(e => e.NewName));
                Assert.All(entries, e => Assert.Null(e.Problem));

                var done = BatchRename.Apply(entries);
                Assert.True(File.Exists(Path.Combine(dir.Path, "旅行_01.jpg")));
                Assert.False(File.Exists(Path.Combine(dir.Path, "IMG_3.jpg")));

                BatchRename.Undo(done);
                Assert.True(File.Exists(Path.Combine(dir.Path, "IMG_3.jpg")));
                Assert.False(File.Exists(Path.Combine(dir.Path, "旅行_01.jpg")));
            }
        }

        [Fact]
        public void SwapsNamesWithoutConflict()
        {
            using (var dir = new TempDirectory())
            {
                File.WriteAllText(Path.Combine(dir.Path, "1.txt"), "first");
                File.WriteAllText(Path.Combine(dir.Path, "2.txt"), "second");
                var entries = new[] { "2.txt", "1.txt" }.Select(n => new RenameEntry(Path.Combine(dir.Path, n), DateTime.Now)).ToList();
                BatchRename.Plan(entries, new RenameRule { Mode = RenameMode.Number, Start = 1, Digits = 1 });
                Assert.All(entries, e => Assert.Null(e.Problem));
                BatchRename.Apply(entries);
                Assert.Equal("second", File.ReadAllText(Path.Combine(dir.Path, "1.txt")));
                Assert.Equal("first", File.ReadAllText(Path.Combine(dir.Path, "2.txt")));
            }
        }

        [Fact]
        public void FlagsBadAndDuplicateNames()
        {
            using (var dir = new TempDirectory())
            {
                dir.CreateFile("已存在.txt");
                var entries = Files(dir, "a.txt", "b.txt", "c.txt");
                BatchRename.Plan(entries, new RenameRule { Mode = RenameMode.Replace, Find = "a", ReplaceWith = "已存在" });
                Assert.Equal("文件夹里已经有叫这个名字的文件", entries[0].Problem);
                Assert.False(entries[1].Changes);

                BatchRename.Plan(entries, new RenameRule { Mode = RenameMode.Affix, Prefix = "x?" });
                Assert.All(entries, e => Assert.Contains("?", e.Problem));

                BatchRename.Plan(entries, new RenameRule { Mode = RenameMode.Date });
                Assert.Equal(new[] { "2026-12-18 143005.txt", "2026-12-18 143005_2.txt", "2026-12-18 143005_3.txt" }, entries.Select(e => e.NewName));
            }
        }

        [Fact]
        public void ReplacesIgnoringCase()
        {
            using (var dir = new TempDirectory())
            {
                var entries = Files(dir, "Report-DRAFT.docx");
                BatchRename.Plan(entries, new RenameRule { Mode = RenameMode.Replace, Find = "-draft", ReplaceWith = "" });
                Assert.Equal("Report.docx", entries[0].NewName);
            }
        }

        // ---------- 二维码 ----------

        [Fact]
        public void MakesQrCodeForChineseText()
        {
            var modules = QrCodes.Modules("https://example.com/你好", QrLevel.Medium);
            Assert.Equal(modules.GetLength(0), modules.GetLength(1));
            Assert.True(modules.GetLength(0) >= 21);
            var png = QrCodes.Png("YCBox", QrLevel.Low, 10);
            using (var ms = new MemoryStream(png))
            using (var img = Image.FromStream(ms))
                Assert.Equal(img.Width, img.Height);
        }

        // ---------- 图片转文字 ----------

        [Fact]
        public void JoinsChineseWordsWithoutSpaces()
        {
            Assert.Equal("你好世界", WindowsOcr.JoinWords(new[] { "你", "好", "世", "界" }));
            Assert.Equal("Hello World 2026年", WindowsOcr.JoinWords(new[] { "Hello", "World", "2026", "年" }));
        }
    }
}
